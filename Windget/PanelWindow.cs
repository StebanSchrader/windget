using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using XamlGrid = Microsoft.UI.Xaml.Controls.Grid;

namespace Windget;

/// <summary>Cadre centré par-dessus le bureau, absent de la barre des tâches. Se ferme avec Échap ou en cliquant ailleurs.</summary>
public abstract class PanelWindow : Window
{
    readonly double _width, _height;
    readonly Native.SubclassProc _proc;
    bool _closing;
    Microsoft.UI.Dispatching.DispatcherQueueTimer? _outside;

    protected XamlGrid Root { get; } = new()
    {
        Padding = new Thickness(24), RowSpacing = 20, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8),
        BorderBrush = (Brush)Application.Current.Resources["SurfaceStrokeColorFlyoutBrush"],
    };
    public nint Handle { get; }

    protected PanelWindow(string title, double width, double height)
    {
        _width = width; _height = height;
        Handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Title = title;
        SystemBackdrop = new WidgetBackdrop();

        var presenter = OverlappedPresenter.Create();
        presenter.SetBorderAndTitleBar(false, false);
        presenter.IsResizable = presenter.IsMaximizable = presenter.IsMinimizable = false;
        AppWindow.SetPresenter(presenter);
        AppWindow.IsShownInSwitchers = false;
        var ex = (long)Native.GetWindowLongPtrW(Handle, Native.GWL_EXSTYLE);
        Native.SetWindowLongPtrW(Handle, Native.GWL_EXSTYLE, (nint)((ex | Native.WS_EX_TOOLWINDOW) & ~Native.WS_EX_APPWINDOW));
        var round = 2;
        if (Native.DwmSetWindowAttribute(Handle, 33, ref round, sizeof(int)) != 0) Root.CornerRadius = default; // Windows 10 : fenêtres carrées.
        _proc = (h, m, w, l, _, _) => m == 0x83 && w != 0 ? 0 : Native.DefSubclassProc(h, m, w, l); // Pas de cadre système.
        Native.SetWindowSubclass(Handle, _proc, 1, 0);

        Content = Root;
        Root.KeyDown += (_, e) => { if (e.Key == Windows.System.VirtualKey.Escape) Dismiss(); };
    }

    public void Open()
    {
        Native.GetCursorPos(out var p);
        var s = Screen.At(p.X, p.Y);
        // Deux fois : la première place la fenêtre sur l'écran, dont l'échelle peut changer sa taille.
        for (var i = 0; i < 2; i++)
        {
            int w = Math.Min((int)(_width * s.Scale), s.Work.Width - 32), h = Math.Min((int)(_height * s.Scale), s.Work.Height - 32);
            Native.SetWindowPos(Handle, 0, s.Work.Left + (s.Work.Width - w) / 2, s.Work.Top + (s.Work.Height - h) / 2, w, h, Native.SWP_NOACTIVATE | Native.SWP_NOZORDER);
        }
        Activate();
        TakeForeground();
        // En s'ouvrant, le cadre peut perdre et reprendre le premier plan : ce n'est pas un clic ailleurs.
        var timer = DispatcherQueue.CreateTimer();
        timer.Interval = TimeSpan.FromMilliseconds(250);
        timer.IsRepeating = false;
        timer.Tick += (_, _) => { if (_closing) return; TakeForeground(); WatchOutside(); };
        timer.Start();
    }

    /// <summary>
    /// Ferme le cadre quand on clique ailleurs ou qu'on change de fenêtre. L'événement Activated ne suffit pas :
    /// si Windows nous a refusé le premier plan, on ne le perd jamais. On regarde donc, seulement tant que le cadre est ouvert.
    /// </summary>
    void WatchOutside()
    {
        static bool Pressed() => Native.GetAsyncKeyState(1) < 0 || Native.GetAsyncKeyState(2) < 0;
        bool down = Pressed(), active = false;
        _outside = DispatcherQueue.CreateTimer();
        _outside.Interval = TimeSpan.FromMilliseconds(30);
        _outside.Tick += (_, _) =>
        {
            var front = Native.GetForegroundWindow();
            if (front == Handle) active = true;
            else if (active && front != 0) { Dismiss(); return; }

            // Seul le début du clic compte : on peut sélectionner du texte et finir le geste dehors.
            var was = down;
            down = Pressed();
            if (was || !down) return;
            Native.GetCursorPos(out var p);
            Native.GetWindowRect(Handle, out var r);
            if (p.X < r.Left || p.X >= r.Right || p.Y < r.Top || p.Y >= r.Bottom) Dismiss();
        };
        _outside.Start();
    }

    void TakeForeground()
    {
        if (Native.GetForegroundWindow() == Handle) return;
        if (Native.SetForegroundWindow(Handle) && Native.GetForegroundWindow() == Handle) return;
        // Ouvert depuis le menu de l'Explorateur, Windows peut nous refuser le premier plan :
        // sans lui, le cadre n'aurait pas le clavier et ne se fermerait pas tout seul.
        uint me = Native.GetCurrentThreadId(), other = Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out _);
        Native.AttachThreadInput(me, other, true);
        Native.SetForegroundWindow(Handle);
        Native.AttachThreadInput(me, other, false);
    }

    public void Dismiss()
    {
        if (_closing) return;
        _closing = true;
        _outside?.Stop();
        AppWindow.Hide();
        DispatcherQueue.TryEnqueue(Close);
    }
}
