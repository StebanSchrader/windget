using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace Windget;

/// <summary>
/// Dit quand personne ne peut voir le bureau : session verrouillée, écrans éteints,
/// ou écran entièrement couvert par une fenêtre. Dans le doute, le bureau est visible :
/// un widget figé sous les yeux est bien pire qu'un peu de travail inutile.
/// À créer, utiliser et libérer sur le thread de l'interface.
/// </summary>
public sealed unsafe class DesktopWatch : IDisposable
{
    const uint Foreground = 3, MoveSizeEnd = 0xB, MinimizeStart = 0x16, MinimizeEnd = 0x17;
    const uint Destroyed = 0x8001, Hide = 0x8003, Moved = 0x800B, Cloaked = 0x8017, Uncloaked = 0x8018;
    const uint SkipOwn = 2;
    const long Topmost = 8, ClickThrough = 0x20, Layered = 0x80000, NoRedirection = 0x200000;

    // Le terminal Windows peut être translucide sans que rien ne l'indique de l'extérieur.
    static readonly HashSet<string> SeeThrough =
    [
        "Progman", "WorkerW", "Shell_TrayWnd", "Shell_SecondaryTrayWnd", "Windows.UI.Core.CoreWindow", "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame", "ForegroundStaging", "TopLevelWindowForOverflowXamlIsland", "CASCADIA_HOSTING_WINDOW_CLASS",
    ];

    // Appelés par Windows : gardés ici pour que le ramasse-miettes ne les emporte pas.
    readonly Native.WinEventProc _onEvent;
    readonly Native.SubclassProc _onMessage;
    readonly EnumProc _onWindow;
    readonly Native.MonitorProc _onMonitor;

    readonly DispatcherQueueTimer _soon, _safety;
    readonly List<nint> _hooks = [];
    readonly Dictionary<uint, nint> _moves = [], _ends = []; // Par thread ; 0 : à réécouter.
    readonly nint _window;
    nint _power;
    int _delay; // 0 : aucune vérification en attente.
    bool _locked, _off, _dark, _disposed;

    readonly List<(string Name, RECT Work)> _screens = [];
    readonly HashSet<string> _covered = [], _open = [];
    readonly HashSet<nint> _covers = [];
    HashSet<string> _hidden = [];
    nint _front;

    /// <summary>Une réponse a changé.</summary>
    public event Action? Changed;
    public bool AllHidden { get; private set; }
    /// <summary>« device » est le nom de l'écran pour Windows (\\.\DISPLAY2). Un écran inconnu est visible.</summary>
    public bool Hidden(string device) => _hidden.Contains(device);

    public DesktopWatch()
    {
        var ui = DispatcherQueue.GetForCurrentThread();
        _soon = ui.CreateTimer(); _soon.IsRepeating = false; _soon.Tick += (_, _) => { _delay = 0; Evaluate(); };
        // Filet de sécurité, seulement tant que quelque chose est caché : un signal manqué ne fige pas un widget.
        _safety = ui.CreateTimer(); _safety.Interval = TimeSpan.FromSeconds(5); _safety.Tick += (_, _) => Refresh();

        _onEvent = OnEvent; _onMessage = OnMessage; _onWindow = OnWindow; _onMonitor = OnMonitor;
        _window = Native.CreateWindowExW(0, "Static", "Windget.DesktopWatch", 0x80000000, 0, 0, 0, 0, 0, 0, 0, 0);
        Native.SetWindowSubclass(_window, _onMessage, 1, 0);
        WTSRegisterSessionNotification(_window, 0);
        AskPower();
        _locked = SessionLocked();

        Hook(Foreground, Foreground, 0);
        Hook(MoveSizeEnd, MoveSizeEnd, SkipOwn);
        Hook(MinimizeStart, MinimizeEnd, SkipOwn);
        Hook(Cloaked, Uncloaked, SkipOwn); // Changement de bureau virtuel.
        Evaluate();
    }

    void Hook(uint min, uint max, uint flags)
    {
        var hook = Native.SetWinEventHook(min, max, 0, _onEvent, 0, 0, flags);
        if (hook != 0) _hooks.Add(hook);
    }

    /// <summary>Revérifie tout, tout de suite.</summary>
    public void Refresh()
    {
        if (_disposed) return;
        if (_locked) _locked = SessionLocked();
        if (_off) AskPower();
        Evaluate();
    }

    /// <summary>Windows répond à chaque inscription par l'état actuel des écrans : se réinscrire, c'est le redemander.</summary>
    void AskPower()
    {
        if (_power != 0) UnregisterPowerSettingNotification(_power);
        var display = new Guid("6fe69556-704a-47a0-8f24-c28d936fda47"); // GUID_CONSOLE_DISPLAY_STATE
        _power = RegisterPowerSettingNotification(_window, ref display, 0);
        if (_power == 0) _off = false;
    }

    static bool SessionLocked()
    {
        if (!WTSQuerySessionInformationW(0, -1, 25 /* WTSSessionInfoEx */, out var info, out var size)) return false;
        var locked = size >= 20 && *(int*)info == 1 && *(int*)(info + 16) == 0;
        WTSFreeMemory(info);
        return locked;
    }

    /// <summary>Les signaux arrivent en rafale : une seule vérification pour tous, au plus tard dans « ms ».</summary>
    void Soon(int ms)
    {
        if (_disposed || _delay != 0 && _delay <= ms) return;
        _delay = ms;
        _soon.Stop();
        _soon.Interval = TimeSpan.FromMilliseconds(ms);
        _soon.Start();
    }

    void OnEvent(nint hook, uint ev, nint h, int obj, int child, uint thread, uint time)
    {
        if (_dark || _disposed) return;
        try
        {
            if (obj == 0 && child == 0 && (ev is < Destroyed or > Moved || h == _front || _covers.Contains(h))) Soon(_hidden.Count > 0 ? 30 : 250);
            // Souris ou curseur de texte : jusqu'à 250 signaux par seconde. On cesse d'écouter jusqu'à la prochaine
            // vérification, qui réécoute avant de regarder : rien n'est perdu.
            else if (ev == Moved && _moves.TryGetValue(thread, out var noisy) && noisy == hook) { UnhookWinEvent(hook); _moves[thread] = 0; Soon(250); }
        }
        catch (Exception) { }
    }

    nint OnMessage(nint h, uint m, nint w, nint l, nuint id, nuint data)
    {
        try
        {
            switch (m)
            {
                case 0x2B1: // WM_WTSSESSION_CHANGE
                    if (w == 7) { _locked = true; _safety.Stop(); _safety.Start(); }
                    else if (w == 8) _locked = false;
                    Soon(1);
                    break;
                case 0x218 when w == 0x8013 && l != 0: // PBT_POWERSETTINGCHANGE ; 0 : éteints, 1 : allumés, 2 : assombris.
                    var off = *(int*)(l + 20) == 0;
                    if (off != _off) { _off = off; Soon(1); }
                    break;
                case 0x218 when w == 7: // Réveil du PC par l'utilisateur.
                    _off = false; Soon(1);
                    break;
                case Native.WM_DISPLAYCHANGE:
                case Native.WM_SETTINGCHANGE when w == 0x2F: // SPI_SETWORKAREA
                    Soon(30);
                    break;
            }
        }
        catch (Exception) { }
        return Native.DefSubclassProc(h, m, w, l);
    }

    void Evaluate()
    {
        if (_disposed) return;
        // À distance, l'écran éteint du PC ne dit rien de ce que voit l'utilisateur.
        _dark = _locked || _off && Native.GetSystemMetrics(0x1000 /* SM_REMOTESESSION */) == 0;
        // Dans le noir on garde les écrans connus : certains se débranchent en s'éteignant.
        if (!_dark || _screens.Count == 0) Look();
        var hidden = _dark ? _screens.Select(s => s.Name).ToHashSet() : new HashSet<string>(_covered);
        var all = _dark || _screens.Count > 0 && _screens.All(s => hidden.Contains(s.Name));

        if (!all && hidden.Count == 0) _safety.Stop();
        else if (!_safety.IsRunning) _safety.Start();

        if (all == AllHidden && hidden.SetEquals(_hidden)) return;
        AllHidden = all; _hidden = hidden;
        Changed?.Invoke();
    }

    void Look()
    {
        _front = Native.GetForegroundWindow();
        var front = Native.GetWindowThreadProcessId(_front, out var pid);
        // Le bureau et nos fenêtres ne couvrent rien : inutile d'écouter leurs mouvements.
        if (front == 0 || pid == (uint)Environment.ProcessId || SeeThrough.Contains(Native.ClassOf(_front))) front = 0;
        // Écouter avant de regarder : rien ne se perd entre les deux.
        if (front != 0) _moves.TryAdd(front, 0);
        foreach (var t in _moves.Where(m => m.Value == 0).Select(m => m.Key).ToList()) _moves[t] = Listen(t, Moved, Moved);

        _screens.Clear();
        Native.EnumDisplayMonitors(0, 0, _onMonitor, 0);
        _covered.Clear(); _open.Clear(); _covers.Clear();
        EnumWindows(_onWindow, 0);

        var threads = _covers.Select(h => Native.GetWindowThreadProcessId(h, out _)).Where(t => t != 0).ToHashSet();
        Follow(_ends, threads, Destroyed, Hide);
        if (front != 0) threads.Add(front);
        Follow(_moves, threads, Moved, Moved);
    }

    nint Listen(uint thread, uint min, uint max) => Native.SetWinEventHook(min, max, 0, _onEvent, 0, thread, SkipOwn);

    void Follow(Dictionary<uint, nint> hooks, HashSet<uint> threads, uint min, uint max)
    {
        foreach (var t in hooks.Keys.Where(t => !threads.Contains(t)).ToList()) { UnhookWinEvent(hooks[t]); hooks.Remove(t); }
        foreach (var t in threads) if (!hooks.ContainsKey(t)) hooks[t] = Listen(t, min, max);
    }

    bool OnMonitor(nint m, nint dc, nint rect, nint data)
    {
        var i = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
        if (Native.GetMonitorInfoW(m, ref i)) _screens.Add((i.Device, i.Work));
        return true;
    }

    /// <summary>Fenêtres de haut en bas : pour chaque écran, la première qui compte décide.</summary>
    bool OnWindow(nint h, nint data)
    {
        try
        {
            if (!IsWindowVisible(h) || IsIconic(h) || !Native.GetWindowRect(h, out var r) || r.Width <= 0 || r.Height <= 0) return true;
            Native.GetWindowThreadProcessId(h, out var pid);
            var own = pid == (uint)Environment.ProcessId;
            foreach (var s in _screens)
            {
                if (_covered.Contains(s.Name) || _open.Contains(s.Name)) continue;
                if (own)
                {
                    // Un widget passé devant, par exemple pendant un glisser.
                    if (r.Left < s.Work.Right && s.Work.Left < r.Right && r.Top < s.Work.Bottom && s.Work.Top < r.Bottom && !IsCloaked(h)) _open.Add(s.Name);
                }
                else if (Contains(r, s.Work))
                {
                    // « Afficher le bureau » le fait passer devant les fenêtres.
                    if (Native.ClassOf(h) is "Progman" or "WorkerW") { if (!IsCloaked(h)) _open.Add(s.Name); }
                    else if (Opaque(h, r, s.Work)) { _covered.Add(s.Name); _covers.Add(h); }
                }
            }
            return _covered.Count + _open.Count < _screens.Count;
        }
        catch (Exception) { _covered.Clear(); return false; }
    }

    // Avec la barre des tâches masquée, certaines fenêtres lui laissent un ou deux pixels.
    static bool Contains(RECT r, RECT work) => r.Left <= work.Left + 2 && r.Top <= work.Top + 2 && r.Right >= work.Right - 2 && r.Bottom >= work.Bottom - 2;

    static bool IsCloaked(nint h) => DwmGetWindowAttribute(h, 14, out int cloaked, sizeof(int)) == 0 && cloaked != 0;

    static bool Opaque(nint h, RECT r, RECT work)
    {
        var ex = (long)Native.GetWindowLongPtrW(h, Native.GWL_EXSTYLE);
        if ((ex & (ClickThrough | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE)) != 0) return false;
        // Sans surface classique et toujours devant : souvent une surcouche transparente (jeux, captures).
        if ((ex & NoRedirection) != 0 && (ex & Topmost) != 0) return false;
        if ((ex & Layered) != 0 && !(GetLayeredWindowAttributes(h, out _, out var alpha, out var flags) && flags == 2 && alpha == 255)) return false;
        if (IsCloaked(h) || SeeThrough.Contains(Native.ClassOf(h))) return false;
        // GetWindowRect compte des bordures invisibles ; seul le cadre dessiné cache quelque chose.
        if (DwmGetWindowAttribute(h, 9, out RECT frame, sizeof(RECT)) != 0 || !Contains(frame, work)) return false;
        // Fenêtre découpée : 0, pas de découpe ; 2, un simple rectangle.
        return GetWindowRgnBox(h, out var cut) switch
        {
            0 => true,
            2 => Contains(new RECT(r.Left + cut.Left, r.Top + cut.Top, cut.Width, cut.Height), work),
            _ => false,
        };
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _soon.Stop(); _safety.Stop();
        foreach (var hook in _hooks.Concat(_moves.Values).Concat(_ends.Values)) UnhookWinEvent(hook);
        _hooks.Clear(); _moves.Clear(); _ends.Clear();
        if (_power != 0) UnregisterPowerSettingNotification(_power);
        WTSUnRegisterSessionNotification(_window);
        DestroyWindow(_window);
        Changed = null;
    }

    delegate bool EnumProc(nint h, nint data);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, nint data);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(nint h);
    [DllImport("user32.dll")] static extern bool IsIconic(nint h);
    [DllImport("user32.dll")] static extern bool DestroyWindow(nint h);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(nint hook);
    [DllImport("user32.dll")] static extern bool GetLayeredWindowAttributes(nint h, out uint key, out byte alpha, out uint flags);
    [DllImport("user32.dll")] static extern int GetWindowRgnBox(nint h, out RECT r);
    [DllImport("user32.dll")] static extern nint RegisterPowerSettingNotification(nint h, ref Guid setting, uint flags);
    [DllImport("user32.dll")] static extern bool UnregisterPowerSettingNotification(nint handle);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int attr, out int v, int size);
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(nint h, int attr, out RECT v, int size);
    [DllImport("wtsapi32.dll")] static extern bool WTSRegisterSessionNotification(nint h, uint flags);
    [DllImport("wtsapi32.dll")] static extern bool WTSUnRegisterSessionNotification(nint h);
    [DllImport("wtsapi32.dll")] static extern bool WTSQuerySessionInformationW(nint server, int session, int info, out nint buffer, out int size);
    [DllImport("wtsapi32.dll")] static extern void WTSFreeMemory(nint p);
}
