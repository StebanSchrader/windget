using System.Diagnostics;
using Windget.Widgets;
using Microsoft.UI.Composition;
using Microsoft.UI.Composition.SystemBackdrops;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace Windget;

/// <summary>Cadre d'un widget : ancrage au bureau, déplacement et redimensionnement.</summary>
public sealed class WidgetWindow : Window
{
    [Flags] enum Edge { None = 0, Left = 1, Top = 2, Right = 4, Bottom = 8 }

    sealed partial class Root : Microsoft.UI.Xaml.Controls.Grid
    {
        public void SetCursor(InputSystemCursorShape s) => ProtectedCursor = InputSystemCursor.Create(s);
    }

    const double EdgeDip = 10;

    readonly WidgetManager _manager;
    readonly IWidget _widget;
    readonly Root _root = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    readonly Microsoft.UI.Xaml.Controls.Grid _content = new();
    readonly Native.SubclassProc _proc;
    bool _dragging;
    /// <summary>Sorti de la galerie et pas encore lâché : il passe au-dessus de toutes les fenêtres.</summary>
    bool _carried;
    Edge _edge;
    InputSystemCursorShape? _cursor;
    readonly Stopwatch _lastMove = new();
    POINT _start;
    RECT _startRect;
    RECT? _target;
    Slot? _preview;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? _animation;

    public nint Handle { get; }
    public WidgetState State { get; }
    /// <summary>Place réelle : diffère de State.Slot quand l'écran d'origine est débranché.</summary>
    public Slot Placed { get; private set; }
    /// <summary>Tenu par la souris : sa place se décidera quand il sera lâché.</summary>
    public bool Held => _dragging;
    public string WidgetName => _widget.Name;
    /// <summary>Nom GDI de l'écran où il se trouve.</summary>
    public string Device { get; private set; } = "";
    /// <summary>Personne ne le voit : il peut cesser de travailler.</summary>
    public bool Paused { set { if (_widget is IPausable p) p.Paused = value; } }

    public WidgetWindow(WidgetManager manager, IWidget widget, WidgetState state)
    {
        _manager = manager; _widget = widget; State = state; Placed = state.Slot;
        Handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Title = widget.Name;
        if (widget is IConfigurable c) { c.Settings = state.Settings; c.SettingsRequested += OpenSettings; }
        SystemBackdrop = new WidgetBackdrop();
        // Le contenu grandit et rétrécit avec les icônes de l'utilisateur.
        _root.Children.Add(new Viewbox { Child = _content, Stretch = Stretch.Uniform });
        _content.Children.Add(widget.View);
        _root.SizeChanged += (_, _) => FitContent();
        Content = _root;

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;

        var round = 2;
        Native.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int));
        var noBorder = unchecked((int)0xFFFFFFFE);
        Native.DwmSetWindowAttribute(Handle, 34, ref noBorder, sizeof(int));
        _proc = OnMessage;
        Native.SetWindowSubclass(Handle, _proc, 1, 0);
        Anchor();

        _root.PointerPressed += OnPressed;
        _root.PointerMoved += OnMoved;
        _root.PointerReleased += (_, e) => { if (_dragging && !_carried) Follow(); _root.ReleasePointerCapture(e.Pointer); Drop(); };
        _root.PointerCaptureLost += (_, _) => { if (!_carried) Drop(); };
        _root.ContextFlyout = BuildMenu();
        Closed += (_, _) => Release();
    }

    /// <summary>À appeler aussi quand Windows a détruit la fenêtre avec l'Explorateur, sans la fermer.</summary>
    public void Release() { StopAnimation(); _widget.Stop(); }

    public void Show() => AppWindow.Show(false);

    /// <summary>
    /// Le bureau (Progman) devient propriétaire de la fenêtre : elle reste juste au-dessus de lui,
    /// donc visible avec Win+D, et sous toutes les autres fenêtres grâce à WM_WINDOWPOSCHANGING.
    /// </summary>
    public void Anchor()
    {
        var ex = (long)Native.GetWindowLongPtrW(Handle, Native.GWL_EXSTYLE);
        ex = (ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE) & ~Native.WS_EX_APPWINDOW;
        Native.SetWindowLongPtrW(Handle, Native.GWL_EXSTYLE, (nint)ex);
        Native.SetWindowLongPtrW(Handle, Native.GWLP_HWNDPARENT, Native.FindWindowW("Progman", null));
        Native.SetWindowPos(Handle, Native.HWND_BOTTOM, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | 0x20 /* SWP_FRAMECHANGED */);
    }

    unsafe nint OnMessage(nint h, uint m, nint w, nint l, nuint id, nuint data)
    {
        // WM_NCCALCSIZE : le contenu occupe toute la fenêtre, WinUI remettrait sinon un cadre.
        if (m == 0x83 && w != 0) return 0;
        if (m == Native.WM_WINDOWPOSCHANGING)
        {
            var p = (Native.WINDOWPOS*)l;
            if ((p->flags & Native.SWP_NOZORDER) == 0 && !_carried) p->after = Native.HWND_BOTTOM;
        }
        var result = Native.DefSubclassProc(h, m, w, l);
        // En changeant d'écran, WinUI applique sa propre taille : on remet la nôtre.
        if (m == Native.WM_DPICHANGED && _target is { } r) SetRect(r);
        return result;
    }

    /// <summary>Place le widget sur sa case, ou sur l'écran principal si le sien est débranché.</summary>
    public void Place(bool animate)
    {
        var screens = Screen.All();
        if (screens.Count == 0) return;
        var screen = Screen.Find(screens, State.Slot.Screen) ?? screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        MoveTo(screen, screen.Nearest(State.Slot, _manager.Taken(this)), animate);
    }

    /// <summary>Met le widget sur cette case sans toucher à la place enregistrée.</summary>
    public void MoveTo(Screen screen, Slot slot, bool animate)
    {
        Placed = slot;
        Device = screen.Device;
        _widget.Resize(new Widgets.Size(Placed.W, Placed.H));
        if (animate) AnimateTo(screen.ToRect(Placed)); else { StopAnimation(); SetRect(screen.ToRect(Placed)); }
    }

    void SetRect(RECT r)
    {
        _target = r;
        Native.SetWindowPos(Handle, 0, r.Left, r.Top, r.Width, r.Height, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
    }

    /// <summary>Les widgets sont dessinés pour une case de référence, puis mis à l'échelle de la vraie case.</summary>
    void FitContent()
    {
        const double referenceX = 96, referenceY = 103;
        if (_root.XamlRoot == null || _root.ActualWidth < 1 || _root.ActualHeight < 1) return;
        var zoom = Math.Min(Screen.Pitch.X / referenceX, Screen.Pitch.Y / referenceY) / _root.XamlRoot.RasterizationScale;
        _content.Width = _root.ActualWidth / zoom;
        _content.Height = _root.ActualHeight / zoom;
    }

    void OpenSettings()
    {
        if (_widget is not IConfigurable c) return;
        new SettingsWindow(_widget.Name, c, values => SaveSettings(c, values)).Open();
    }

    void SaveSettings(IConfigurable c, Dictionary<string, string> values)
    {
        State.Settings = c.Settings = values;
        _manager.Save();
    }

    /// <summary>Sous-menu d'un réglage à choix : le choix s'applique aussitôt.</summary>
    MenuFlyoutSubItem ChoiceMenu(IConfigurable c, SettingField field, MenuFlyout menu)
    {
        var sub = new MenuFlyoutSubItem { Text = field.Label };
        foreach (var choice in field.Choices!)
        {
            var item = new RadioMenuFlyoutItem { Text = choice.Label, GroupName = field.Key };
            item.Click += (_, _) => SaveSettings(c, new Dictionary<string, string>(c.Settings) { [field.Key] = choice.Value });
            menu.Opening += (_, _) => item.IsChecked = c.Settings.GetValueOrDefault(field.Key, "") == choice.Value;
            sub.Items.Add(item);
        }
        return sub;
    }

    void SetSize(int w, int h)
    {
        // Écran débranché : changer la taille ne doit pas faire oublier la place d'origine.
        var origin = Screen.Find(Screen.All(), State.Slot.Screen) == null ? State.Slot : Placed;
        State.Slot = origin with { W = Math.Clamp(w, _widget.MinSize.W, _widget.MaxSize.W), H = Math.Clamp(h, _widget.MinSize.H, _widget.MaxSize.H) };
        Place(animate: true);
        _manager.Changed();
    }

    // --- Souris -------------------------------------------------------------

    Edge EdgeAt(PointerRoutedEventArgs e)
    {
        var p = e.GetCurrentPoint(_root).Position;
        var edge = Edge.None;
        if (p.X < EdgeDip) edge |= Edge.Left; else if (p.X > _root.ActualWidth - EdgeDip) edge |= Edge.Right;
        if (p.Y < EdgeDip) edge |= Edge.Top; else if (p.Y > _root.ActualHeight - EdgeDip) edge |= Edge.Bottom;
        return edge;
    }

    static InputSystemCursorShape CursorFor(Edge e) => e switch
    {
        Edge.Left or Edge.Right => InputSystemCursorShape.SizeWestEast,
        Edge.Top or Edge.Bottom => InputSystemCursorShape.SizeNorthSouth,
        Edge.Left | Edge.Top or Edge.Right | Edge.Bottom => InputSystemCursorShape.SizeNorthwestSoutheast,
        Edge.Right | Edge.Top or Edge.Left | Edge.Bottom => InputSystemCursorShape.SizeNortheastSouthwest,
        _ => InputSystemCursorShape.Arrow,
    };

    void OnPressed(object sender, PointerRoutedEventArgs e)
    {
        if (!e.GetCurrentPoint(_root).Properties.IsLeftButtonPressed || !_root.CapturePointer(e.Pointer)) return;
        StopAnimation();
        _edge = EdgeAt(e);
        Native.GetCursorPos(out _start);
        Native.GetWindowRect(Handle, out _startRect);
        _dragging = true;
        _preview = null;
    }

    void OnMoved(object sender, PointerRoutedEventArgs e)
    {
        if (!_dragging)
        {
            var shape = CursorFor(EdgeAt(e));
            if (shape != _cursor) _root.SetCursor((_cursor = shape).Value);
            return;
        }
        // Une souris peut envoyer 1000 positions par seconde : inutile d'aller plus vite que l'écran.
        if (_lastMove.IsRunning && _lastMove.ElapsedMilliseconds < 7) return;
        _lastMove.Restart();
        Follow();
    }

    /// <summary>Amène le widget sous la souris, ou étire le bord tenu.</summary>
    void Follow()
    {
        Native.GetCursorPos(out var p);
        int dx = p.X - _start.X, dy = p.Y - _start.Y;
        var r = _startRect;
        if (_edge == Edge.None)
        {
            // Le widget garde la même taille apparente en passant sur un écran d'une autre échelle.
            var s = Screen.At(p.X, p.Y);
            int w = s.Width(Placed.W), h = s.Height(Placed.H);
            var fx = (double)(_start.X - r.Left) / r.Width; var fy = (double)(_start.Y - r.Top) / r.Height;
            r = new RECT(p.X - (int)(fx * w), p.Y - (int)(fy * h), w, h);
            SetRect(r);
            Preview(r);
            return;
        }
        var screen = Screen.All().FirstOrDefault(s => s.Name == Placed.Screen);
        if (screen == null) return;
        int minW = screen.Width(_widget.MinSize.W), maxW = screen.Width(_widget.MaxSize.W);
        int minH = screen.Height(_widget.MinSize.H), maxH = screen.Height(_widget.MaxSize.H);
        if (_edge.HasFlag(Edge.Left)) r.Left = r.Right - Math.Clamp(r.Width - dx, minW, maxW);
        if (_edge.HasFlag(Edge.Right)) r.Right = r.Left + Math.Clamp(r.Width + dx, minW, maxW);
        if (_edge.HasFlag(Edge.Top)) r.Top = r.Bottom - Math.Clamp(r.Height - dy, minH, maxH);
        if (_edge.HasFlag(Edge.Bottom)) r.Bottom = r.Top + Math.Clamp(r.Height + dy, minH, maxH);
        SetRect(r);
        _widget.Resize(new Widgets.Size(screen.CellsX(r.Width), screen.CellsY(r.Height)));
        Preview(r);
    }

    /// <summary>Les icônes s'écartent dès que le widget change de case, sans attendre qu'on le lâche.</summary>
    void Preview(RECT r)
    {
        _manager.Tick();
        var slot = SlotFor(r);
        if (slot == (_preview ?? Placed)) return;
        _preview = slot;
        _manager.Preview(this, slot);
    }

    /// <summary>Place que prendrait le widget s'il était lâché ici.</summary>
    Slot SlotFor(RECT r)
    {
        var screens = Screen.All();
        if (_edge == Edge.None)
        {
            var s = Screen.At((r.Left + r.Right) / 2, (r.Top + r.Bottom) / 2);
            return s.Nearest(Placed with { Screen = s.Name, Col = s.ColAt(r.Left), Row = s.RowAt(r.Top) }, _manager.Taken(this));
        }
        if (screens.FirstOrDefault(s => s.Name == Placed.Screen) is not { } screen) return Placed;
        int w = screen.CellsX(r.Width), h = screen.CellsY(r.Height);
        return screen.Nearest(Placed with
        {
            W = w, H = h,
            Col = _edge.HasFlag(Edge.Left) ? Placed.Col + Placed.W - w : Placed.Col,
            Row = _edge.HasFlag(Edge.Top) ? Placed.Row + Placed.H - h : Placed.Row,
        }, _manager.Taken(this));
    }

    /// <summary>Accroche le widget à la souris. C'est la galerie qui tient le clic, on suit donc le bouton nous-mêmes.</summary>
    public void CarryFrom(Screen screen, POINT p)
    {
        int w = screen.Width(Placed.W), h = screen.Height(Placed.H);
        _startRect = new RECT(p.X - w / 2, p.Y - h / 2, w, h);
        _start = p;
        _edge = Edge.None;
        _preview = null;
        _dragging = _carried = true;
        SetRect(_startRect);
        Show();
        Native.SetWindowPos(Handle, -1, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);

        var button = Native.GetSystemMetrics(23) != 0 ? 2 : 1; // Boutons de souris inversés.
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(8);
        timer.Tick += (_, _) =>
        {
            Follow();
            if (Native.GetAsyncKeyState(button) < 0) return;
            timer.Stop();
            _carried = false;
            Anchor();
            Drop();
        };
        timer.Start();
    }

    void Drop()
    {
        if (!_dragging || _carried) return;
        _dragging = false;
        Native.GetWindowRect(Handle, out var r);
        // Un simple clic ne déplace rien.
        if (_preview == null && Placed.Col >= 0 && r.Left == _startRect.Left && r.Top == _startRect.Top && r.Width == _startRect.Width && r.Height == _startRect.Height) return;
        State.Slot = SlotFor(r);
        Place(animate: true);
        State.Slot = Placed;
        _manager.Changed();
    }

    void AnimateTo(RECT to)
    {
        StopAnimation();
        Native.GetWindowRect(Handle, out var from);
        var clock = Stopwatch.StartNew();
        // Pas CompositionTarget.Rendering : s'en désabonner ne suffisait pas à arrêter l'animation.
        var timer = _animation = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(8);
        timer.Tick += (_, _) =>
        {
            if (_animation != timer) return;
            var t = Math.Min(1, clock.Elapsed.TotalMilliseconds / 180);
            if (t >= 1) { StopAnimation(); SetRect(to); return; }
            var k = 1 - Math.Pow(1 - t, 3);
            int Mix(int a, int b) => (int)Math.Round(a + (b - a) * k);
            SetRect(new RECT { Left = Mix(from.Left, to.Left), Top = Mix(from.Top, to.Top), Right = Mix(from.Right, to.Right), Bottom = Mix(from.Bottom, to.Bottom) });
        };
        timer.Start();
    }

    void StopAnimation()
    {
        _animation?.Stop();
        _animation = null;
    }

    // --- Menu ---------------------------------------------------------------

    MenuFlyout BuildMenu()
    {
        var menu = new MenuFlyout();
        MenuFlyoutItem Item(string text, Action run)
        {
            var i = new MenuFlyoutItem { Text = text };
            i.Click += (_, _) => run();
            menu.Items.Add(i);
            return i;
        }
        Item("Petit", () => SetSize(2, 2));
        Item("Moyen", () => SetSize(4, 2));
        Item("Grand", () => SetSize(4, 4));
        menu.Items.Add(new MenuFlyoutSeparator());
        if (_widget is IConfigurable c)
            foreach (var field in c.Fields.Where(f => f.Choices != null)) menu.Items.Add(ChoiceMenu(c, field, menu));
        var common = menu.Items.Count;
        if (_widget is IConfigurable s && s.Fields.Any(f => f.Choices == null)) Item("Réglages…", OpenSettings);
        Item("Ajouter un widget…", _manager.ShowGallery);
        var remove = Item("Supprimer ce widget", () => _manager.Remove(this));
        // Fond rouge, léger au repos et vif au survol.
        static SolidColorBrush Red(byte alpha) => new(Windows.UI.Color.FromArgb(alpha, 0xD1, 0x34, 0x38));
        remove.Background = Red(0x59);
        remove.Resources["MenuFlyoutItemBackgroundPointerOver"] = Red(0xFF);
        remove.Resources["MenuFlyoutItemBackgroundPressed"] = Red(0xCC);
        remove.Resources["MenuFlyoutItemForegroundPointerOver"] = remove.Resources["MenuFlyoutItemForegroundPressed"] = new SolidColorBrush(Microsoft.UI.Colors.White);
        menu.Items.Add(new MenuFlyoutSeparator());
        Item("Quitter Windget", _manager.Quit);
        var auto = new ToggleMenuFlyoutItem { Text = "Réorganiser automatiquement les icônes" };
        auto.Click += (_, _) => _manager.AutoArrangeIcons = auto.IsChecked;
        menu.Items.Insert(common, auto);
        var startup = new ToggleMenuFlyoutItem { Text = "Lancer au démarrage de Windows" };
        startup.Click += (_, _) => Startup.Enabled = startup.IsChecked;
        menu.Items.Insert(common + 1, startup);
        menu.Opening += (_, _) => { auto.IsChecked = _manager.AutoArrangeIcons; startup.IsChecked = Startup.Enabled; };
        // Sans fenêtre active, un clic ailleurs ne fermerait pas le menu.
        menu.Opening += (_, _) => Native.SetForegroundWindow(Handle);
        return menu;
    }
}

/// <summary>Flou acrylique qui reste actif : par défaut, Windows l'éteint sur une fenêtre inactive.</summary>
sealed partial class WidgetBackdrop : SystemBackdrop
{
    DesktopAcrylicController? _controller;
    SystemBackdropConfiguration? _config;
    FrameworkElement? _themeSource;

    protected override void OnTargetConnected(ICompositionSupportsSystemBackdrop target, XamlRoot root)
    {
        base.OnTargetConnected(target, root);
        _config = new SystemBackdropConfiguration { IsInputActive = true };
        _themeSource = root.Content as FrameworkElement;
        if (_themeSource != null) _themeSource.ActualThemeChanged += OnTheme;
        UpdateTheme();
        _controller = new DesktopAcrylicController();
        _controller.AddSystemBackdropTarget(target);
        _controller.SetSystemBackdropConfiguration(_config);
    }

    protected override void OnTargetDisconnected(ICompositionSupportsSystemBackdrop target)
    {
        base.OnTargetDisconnected(target);
        if (_themeSource != null) _themeSource.ActualThemeChanged -= OnTheme;
        _controller?.RemoveSystemBackdropTarget(target);
        _controller?.Dispose();
        _controller = null;
    }

    // La configuration par défaut remettrait IsInputActive à false : on ne l'applique pas.
    protected override void OnDefaultSystemBackdropConfigurationChanged(ICompositionSupportsSystemBackdrop target, XamlRoot root) { }

    void OnTheme(FrameworkElement s, object e) => UpdateTheme();
    void UpdateTheme()
    {
        if (_config != null) _config.Theme = _themeSource?.ActualTheme == ElementTheme.Light ? SystemBackdropTheme.Light : SystemBackdropTheme.Dark;
    }
}
