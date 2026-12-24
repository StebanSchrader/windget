using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using XamlGrid = Microsoft.UI.Xaml.Controls.Grid;

namespace Windget;

/// <summary>Bandeau « … supprimé / Annuler », posé quelques secondes à la place du widget, sans jamais prendre le focus.</summary>
public sealed class UndoWindow : Window
{
    const double MaxWidthDip = 420, MarginDip = 8;

    readonly RECT _near;
    readonly nint _handle;
    readonly Native.SubclassProc _proc; // Gardé ici : Windows l'appelle, le ramasse-miettes ne le voit pas.
    readonly DispatcherQueueTimer _timer;
    readonly Stopwatch _clock = new();
    readonly TextBlock _text;
    readonly XamlGrid _root = new()
    {
        Padding = new Thickness(16, 8, 8, 8), ColumnSpacing = 16, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
        BorderBrush = (Brush)Application.Current.Resources["SurfaceStrokeColorFlyoutBrush"],
        Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), // Sans fond, le survol ne serait pas vu partout.
    };
    TimeSpan _left = TimeSpan.FromSeconds(8);
    Windows.Foundation.Size _size;
    double _scale;
    bool _opened, _closing, _closed;

    public UndoWindow(string text, RECT near, Action undo)
    {
        _near = near;
        _handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Title = text;
        SystemBackdrop = new WidgetBackdrop();

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        presenter.IsAlwaysOnTop = true;
        AppWindow.SetPresenter(presenter);
        // Pas d'AppWindow.IsShownInSwitchers : il échoue si l'Explorateur est arrêté, et WS_EX_TOOLWINDOW suffit.
        var ex = (long)Native.GetWindowLongPtrW(_handle, Native.GWL_EXSTYLE);
        ex = (ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE) & ~Native.WS_EX_APPWINDOW;
        Native.SetWindowLongPtrW(_handle, Native.GWL_EXSTYLE, (nint)ex);
        var round = 2;
        if (Native.DwmSetWindowAttribute(_handle, 33, ref round, sizeof(int)) != 0) _root.CornerRadius = default; // Windows 10 : fenêtres carrées.
        _proc = OnMessage;
        Native.SetWindowSubclass(_handle, _proc, 1, 0);

        _text = new TextBlock { Text = text, TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.NoWrap, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        AutomationProperties.SetLiveSetting(_text, AutomationLiveSetting.Polite);
        var button = new Button { Content = "Annuler" };
        AutomationProperties.SetName(button, "Annuler");
        button.Click += (_, _) => End(undo);
        XamlGrid.SetColumn(button, 1);
        _root.ColumnDefinitions.Add(new ColumnDefinition());
        _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _root.Children.Add(_text);
        _root.Children.Add(button);
        Content = _root;

        _timer = DispatcherQueue.CreateTimer();
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Dismiss();
        _root.PointerEntered += (_, _) => Pause();
        _root.PointerExited += (_, _) => Resume();
        Closed += (_, _) => { _closing = _closed = true; _timer.Stop(); };
    }

    public void Open()
    {
        if (_opened || _closing) return;
        _opened = true;
        Fit(); // Sur le bon écran avant de charger, donc à la bonne échelle.
        if (_root.IsLoaded) Ready(); else _root.Loaded += (_, _) => Ready();
        Resume();
    }

    /// <summary>Ferme sans annuler la suppression.</summary>
    public void Dismiss() => End(null);

    void End(Action? undo)
    {
        if (_closing) return;
        _closing = true;
        _timer.Stop();
        AppWindow.Hide();
        // Fermer pendant le clic du bouton détruirait la fenêtre sous ses pieds.
        try { undo?.Invoke(); }
        finally { DispatcherQueue.TryEnqueue(() => { if (!_closed) Close(); }); }
    }

    /// <summary>Montre le bandeau une fois ses styles chargés : avant, le bouton mesure zéro et la taille serait fausse.</summary>
    void Ready()
    {
        if (_closing) return;
        Fit();
        AppWindow.Show(false);
        _scale = _root.XamlRoot.RasterizationScale;
        _root.XamlRoot.Changed += (r, _) =>
        {
            if (_closing || r.RasterizationScale == _scale) return;
            _scale = r.RasterizationScale;
            Fit();
        };
        FrameworkElementAutomationPeer.CreatePeerForElement(_text).RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    // --- Compte à rebours ---------------------------------------------------

    void Pause()
    {
        if (!_clock.IsRunning) return;
        _timer.Stop();
        _left -= _clock.Elapsed;
        _clock.Reset();
    }

    void Resume()
    {
        if (!_opened || _closing || _clock.IsRunning) return;
        _timer.Interval = _left > TimeSpan.Zero ? _left : TimeSpan.FromMilliseconds(1);
        _clock.Start();
        _timer.Start();
    }

    // --- Place --------------------------------------------------------------

    /// <summary>Mesure le contenu, puis place la fenêtre à cette taille.</summary>
    void Fit()
    {
        var s = Target();
        _root.Measure(new(Math.Min(MaxWidthDip, s.Work.Width / s.Scale - 2 * MarginDip), double.PositiveInfinity));
        _size = _root.DesiredSize;
        _root.InvalidateMeasure(); // La vraie mise en page se refait à la taille de la fenêtre.
        // Deux fois : la première place la fenêtre sur l'écran, dont l'échelle peut changer sa taille.
        for (var i = 0; i < 2; i++) Position();
    }

    Screen Target() => Screen.At((_near.Left + _near.Right) / 2, (_near.Top + _near.Bottom) / 2);

    void Position()
    {
        var s = Target();
        var margin = (int)(MarginDip * s.Scale);
        int w = Math.Min((int)Math.Ceiling(_size.Width * s.Scale), s.Work.Width - 2 * margin), h = Math.Min((int)Math.Ceiling(_size.Height * s.Scale), s.Work.Height - 2 * margin);
        var x = Math.Clamp((_near.Left + _near.Right - w) / 2, s.Work.Left + margin, s.Work.Right - margin - w);
        var y = Math.Clamp((_near.Top + _near.Bottom - h) / 2, s.Work.Top + margin, s.Work.Bottom - margin - h);
        Native.SetWindowPos(_handle, 0, x, y, w, h, Native.SWP_NOZORDER | Native.SWP_NOACTIVATE);
    }

    nint OnMessage(nint h, uint m, nint w, nint l, nuint id, nuint data)
    {
        if (m == 0x83 && w != 0) return 0; // Pas de cadre système.
        var result = Native.DefSubclassProc(h, m, w, l);
        // En changeant d'écran, WinUI applique sa propre taille : on remet la nôtre.
        if (m == Native.WM_DPICHANGED && _opened && !_closing) Position();
        return result;
    }
}
