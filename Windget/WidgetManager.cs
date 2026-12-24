using Windget.Widgets;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Windget;

public sealed class WidgetState
{
    public string Type { get; set; } = "clock";
    public Slot Slot { get; set; }
    public Dictionary<string, string> Settings { get; set; } = [];
}

/// <summary>Crée les widgets, retient leur place et les remet en ordre quand le bureau change.</summary>
public sealed class WidgetManager
{
    readonly LayoutStore _store = new(Path.Combine(AppContext.BaseDirectory, "layout.json"));
    /// <summary>Widgets absents de la galerie : on les garde, leur dossier peut revenir.</summary>
    readonly List<WidgetState> _unknown = [];
    readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    readonly List<WidgetWindow> _windows = [];
    readonly DispatcherQueueTimer _refresh;
    readonly Native.WndProc _proc;
    readonly Native.WinEventProc _foreground;
    readonly IconKeeper _icons = new();
    readonly DispatcherQueueTimer _watch, _zoom;
    readonly DesktopWatch _desktop = new();
    UndoWindow? _undo;
    int _failures;
    nint _host = DesktopIcons.Host();
    readonly uint _taskbarCreated = Native.RegisterWindowMessageW("TaskbarCreated");

    public WidgetManager()
    {
        // Les changements d'écran arrivent en rafale : on attend que ça se calme.
        _refresh = _ui.CreateTimer();
        _refresh.Interval = TimeSpan.FromMilliseconds(400);
        _refresh.IsRepeating = false;
        _refresh.Tick += (_, _) => Rebuild();

        // Fenêtre invisible qui n'a pas le bureau pour propriétaire : elle survit à l'Explorateur.
        _proc = OnMessage;
        var cls = new Native.WNDCLASS { name = "Windget.Watcher", proc = System.Runtime.InteropServices.Marshal.GetFunctionPointerForDelegate(_proc) };
        Native.RegisterClassW(ref cls);
        Native.CreateWindowExW(0, cls.name, "", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);

        _watch = _ui.CreateTimer();
        _watch.Interval = TimeSpan.FromSeconds(1.5);
        _watch.Tick += (_, _) => CheckIcons();
        // Ctrl+molette sur le bureau : Windows ne prévient pas, on relit donc la taille des cases.
        _zoom = _ui.CreateTimer();
        _zoom.Interval = TimeSpan.FromMilliseconds(200);
        _zoom.Tick += (_, _) =>
        {
            // Sur Windows 10, les icônes peuvent changer de fenêtre : les widgets passeraient derrière le fond d'écran.
            if (DesktopIcons.Host() is var host && host != _host) { _host = host; foreach (var w in _windows.Where(w => !w.Held)) w.Anchor(); }
            if (!IconKeeper.ReadGrid()) return;
            PlaceAll(animate: true);
            _icons.Arrange(Taken(null), resized: true);
        };
        _zoom.Start();
        _desktop.Changed += ApplyPause;
        _foreground = OnForeground;
        Native.SetWinEventHook(3, 3, 0, _foreground, 0, 0, 0);
    }

    /// <summary>Les icônes ne bougent guère que si le bureau est au premier plan : on ne regarde qu'à ce moment-là.</summary>
    void OnForeground(nint hook, uint ev, nint h, int obj, int child, uint thread, uint time)
    {
        var desktop = h == Native.FindWindowW("Progman", null) || Native.ClassOf(h) == "WorkerW";
        if (desktop) _watch.Start();
        else if (_watch.IsRunning) { _watch.Stop(); CheckIcons(); }
    }

    void CheckIcons()
    {
        if (_icons.Busy || Native.GetAsyncKeyState(1) < 0) return; // Glisser en cours.
        _icons.Arrange(Taken(null));
    }

    public void Tick() => _icons.Tick();

    /// <summary>Le widget est au-dessus de cette place, mais pas encore lâché.</summary>
    public void Preview(WidgetWindow w, Slot slot) => _icons.Preview([.. Taken(w), slot]);

    /// <summary>À appeler quand un widget a changé de place ou de taille.</summary>
    public void Changed() { Save(); _icons.Arrange(Taken(null)); ApplyPause(); }

    /// <summary>Ce que personne ne voit ne travaille pas : widgets cachés, et relecture de la grille si tout le bureau l'est.</summary>
    void ApplyPause()
    {
        foreach (var w in _windows) w.Paused = !w.Held && (_desktop.AllHidden || _desktop.Hidden(w.Device));
        if (_desktop.AllHidden) _zoom.Stop(); else if (!_zoom.IsRunning) _zoom.Start();
    }

    public bool AutoArrangeIcons
    {
        get => _icons.AutoArrange;
        set { _icons.AutoArrange = value; _icons.Arrange(Taken(null)); }
    }

    nint OnMessage(nint h, uint m, nint w, nint l)
    {
        if (m == _taskbarCreated || m is Native.WM_DISPLAYCHANGE or Native.WM_SETTINGCHANGE) { _refresh.Stop(); _refresh.Start(); }
        if (m == Program.OpenGallery) { ShowGallery(); return 0; }
        if (m == 0x10) { Quit(); return 0; } // WM_CLOSE : arrêt propre demandé de l'extérieur.
        return Native.DefWindowProcW(h, m, w, l);
    }

    public void Start()
    {
        IconKeeper.ReadGrid();
        var states = _store.Load();
        _unknown.AddRange(states.Where(s => Catalog.Find(s.Type) == null));
        states.RemoveAll(_unknown.Contains);
        if (Program.GalleryAtStart || (states.Count == 0 && _unknown.Count > 0)) ShowGallery();
        if (states.Count == 0) { if (_gallery == null) Add(Catalog.All[0]); return; }
        foreach (var s in states) _windows.Add(Create(s));
        PlaceAll(animate: false);
        foreach (var w in _windows) w.Show();
        Changed();
    }

    GalleryWindow? _gallery;

    public void ShowGallery()
    {
        if (_gallery == null)
        {
            _gallery = new GalleryWindow(this);
            _gallery.Closed += (_, _) => { _gallery = null; if (_windows.Count == 0 && _undo == null) Quit(); };
        }
        _gallery.Open();
    }

    public void Add(WidgetInfo info)
    {
        var screen = Screen.All().First(s => s.Primary);
        var probe = info.Create();
        var size = probe.DefaultSize;
        probe.Stop();
        // En haut à droite, loin des icônes que Windows range à gauche.
        var slot = screen.Nearest(new Slot(screen.Name, screen.Cols, 0, size.W, size.H), Taken(null));
        Open(new WidgetState { Type = info.Id, Slot = slot });
        Catalog.Used(info);
        Changed();
    }

    /// <summary>Crée un widget sous la souris, bouton enfoncé : il prend sa place quand on le lâche.</summary>
    public void DragNew(WidgetInfo info)
    {
        var widget = info.Create();
        Native.GetCursorPos(out var p);
        var screen = Screen.At(p.X, p.Y);
        var size = widget.DefaultSize;
        // Case hors écran : la première vraie case survolée compte ainsi comme un changement.
        var w = new WidgetWindow(this, widget, new WidgetState { Type = info.Id, Slot = new Slot(screen.Name, -100, 0, size.W, size.H) });
        _windows.Add(w);
        Catalog.Used(info);
        w.CarryFrom(screen, p);
    }

    WidgetWindow Create(WidgetState state)
    {
        var widget = Catalog.Find(state.Type)!.Create();
        if (state.Slot.W < 1 || state.Slot.H < 1) state.Slot = state.Slot with { W = widget.DefaultSize.W, H = widget.DefaultSize.H };
        return new WidgetWindow(this, widget, state);
    }

    void Open(WidgetState state)
    {
        if (Catalog.Find(state.Type) == null) { _unknown.Add(state); return; }
        var w = Create(state);
        _windows.Add(w);
        w.Place(animate: false);
        w.Show();
    }

    /// <summary>Supprime un widget et propose de l'annuler. Sans widget, l'app reste ouverte.</summary>
    public void Remove(WidgetWindow w)
    {
        Native.GetWindowRect(w.Handle, out var rect);
        var state = w.State;
        _windows.Remove(w);
        w.Close();
        Changed();
        _undo?.Dismiss();
        var banner = _undo = new UndoWindow($"Widget « {w.WidgetName} » supprimé", rect, () => { Open(state); Changed(); });
        banner.Closed += (_, _) => { if (_undo == banner) _undo = null; };
        banner.Open();
    }

    /// <summary>Recrée les exemplaires d'un widget qui vient d'être mis à jour.</summary>
    public void Reload(string id)
    {
        for (var i = 0; i < _windows.Count; i++)
        {
            if (_windows[i] is not { } old || old.State.Type != id) continue;
            var w = _windows[i] = Create(old.State);
            old.Close();
            w.Place(animate: false);
            w.Show();
        }
        Changed();
    }

    /// <summary>Désinstalle un widget de la communauté et retire ses exemplaires du bureau.</summary>
    public void Uninstall(WidgetInfo info)
    {
        if (info.Repo == null) return;
        _undo?.Dismiss();
        foreach (var w in _windows.Where(w => w.State.Type == info.Id).ToList()) { _windows.Remove(w); w.Close(); }
        Kit.Community.Uninstall(info.Repo);
        Catalog.Refresh();
        Changed();
    }

    public void Quit()
    {
        _icons.Release();
        Application.Current.Exit();
    }

    public IReadOnlyList<Slot> Taken(WidgetWindow? except) => _windows.Where(w => w != except).Select(w => w.Placed).ToList();

    /// <summary>Place tous les widgets ensemble : aucun ne prend la place d'un autre qui revient sur son écran.</summary>
    void PlaceAll(bool animate)
    {
        var screens = Screen.All();
        if (screens.Count == 0) return;
        var windows = _windows.Where(w => !w.Held).ToList();
        foreach (var w in windows)
            if (Screen.Find(screens, w.State.Slot.Screen) is { } s) w.State.Slot = w.State.Slot with { Screen = s.Name };
        var slots = Screen.PlaceAll(windows.Select(w => w.State.Slot).ToList(), screens);
        for (var i = 0; i < windows.Count; i++) windows[i].MoveTo(screens.First(s => s.Name == slots[i].Screen), slots[i], animate);
    }

    void Rebuild()
    {
        var revived = new List<WidgetWindow>();
        try
        {
            // Pendant un redémarrage de l'Explorateur, il n'y a pas encore de bureau où s'ancrer.
            if (Native.FindWindowW("Progman", null) == 0) throw new InvalidOperationException();
            for (var i = 0; i < _windows.Count; i++)
            {
                var old = _windows[i];
                if (Native.IsWindow(old.Handle)) { old.Anchor(); continue; }
                // Son dossier a pu disparaître entre-temps : on garde sa place, comme au démarrage.
                if (Catalog.Find(old.State.Type) == null) { _unknown.Add(old.State); _windows.RemoveAt(i--); old.Release(); continue; }
                revived.Add(_windows[i] = Create(old.State));
                old.Release();
            }
            _failures = 0;
        }
        catch (Exception) { if (_failures++ < 50) _refresh.Start(); }
        IconKeeper.ReadGrid();
        PlaceAll(animate: false);
        foreach (var w in revived) w.Show();
        _icons.Arrange(Taken(null));
        _desktop.Refresh();
        ApplyPause();
    }

    public void Save() => _store.Save(_windows.Select(w => w.State).Concat(_unknown));
}
