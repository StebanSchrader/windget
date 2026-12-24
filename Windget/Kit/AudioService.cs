using System.Runtime.InteropServices;

namespace Windget.Kit;

/// <summary>Volume d'une seule application, comme dans le mélangeur de Windows. Les autres ne bougent pas.</summary>
static unsafe class AudioService
{
    static readonly TimeSpan Fresh = TimeSpan.FromSeconds(2);

    static readonly List<object> _sessions = [];
    static string _app = "", _exe = "";
    static DateTime _readAt;

    /// <summary>De 0 à 100, ou -1 si l'application n'a pas de son ouvert.</summary>
    public static double GetVolume(string app) =>
        Read(app, v => { v.GetMasterVolume(out var level); return Math.Round(level * 100); }, -1);

    public static void SetVolume(string app, double value)
    {
        if (!double.IsFinite(value)) return;
        Write(app, v =>
        {
            v.SetMasterVolume((float)(Math.Clamp(value, 0, 100) / 100), 0);
            if (value > 0) v.SetMute(false, 0); // Monter le son le rétablit, comme dans Windows.
        });
    }

    public static bool GetMuted(string app) => Read(app, v => { v.GetMute(out var muted); return muted; }, false);
    public static void SetMuted(string app, bool muted) => Write(app, v => v.SetMute(muted, 0));

    /// <summary>Une application peut ouvrir plusieurs sons : celui qui joue en ce moment fait foi.</summary>
    static T Read<T>(string app, Func<ISimpleAudioVolume, T> read, T missing)
    {
        try
        {
            Find(app);
            var session = _sessions.FirstOrDefault(s => { ((IAudioSessionControl2)s).GetState(out var state); return state == 1; }) ?? _sessions.FirstOrDefault();
            return session == null ? missing : read((ISimpleAudioVolume)session);
        }
        catch (Exception e) when (IsGone(e)) { _readAt = default; return missing; }
    }

    static void Write(string app, Action<ISimpleAudioVolume> write)
    {
        try
        {
            Find(app);
            foreach (var s in _sessions) write((ISimpleAudioVolume)s);
        }
        catch (Exception e) when (IsGone(e)) { _readAt = default; }
    }

    /// <summary>Sortie débranchée ou application fermée à l'instant.</summary>
    static bool IsGone(Exception e) => e is COMException or InvalidCastException or FileNotFoundException;

    /// <summary>Cherche les sons de l'application sur toutes les sorties : elle ne joue pas forcément sur celle par défaut.</summary>
    static void Find(string app)
    {
        if (app == _app && DateTime.UtcNow - _readAt < Fresh) return;
        foreach (var s in _sessions) Marshal.ReleaseComObject(s);
        _sessions.Clear();
        if (app != _app) { _app = app; _exe = Executable(app); }
        _readAt = DateTime.UtcNow;
        if (app == "") return;

        var enumerator = (IMMDeviceEnumerator)Activator.CreateInstance(Type.GetTypeFromCLSID(new("BCDE0395-E52F-467C-8E3D-C4579291692E"))!)!;
        enumerator.EnumAudioEndpoints(0, 1, out var devices); // Sorties actives.
        devices.GetCount(out var count);
        for (uint i = 0; i < count; i++)
        {
            devices.Item(i, out var device);
            var id = typeof(IAudioSessionManager2).GUID;
            device.Activate(ref id, 23, 0, out var manager);
            ((IAudioSessionManager2)manager).GetSessionEnumerator(out var sessions);
            sessions.GetCount(out var n);
            for (var j = 0; j < n; j++)
            {
                sessions.GetSession(j, out var session);
                var control = (IAudioSessionControl2)session;
                control.GetState(out var state);
                control.GetProcessId(out var pid);
                if (state != 2 && pid != 0 && Belongs(pid)) _sessions.Add(session); else Marshal.ReleaseComObject(session);
            }
            Marshal.ReleaseComObject(sessions); Marshal.ReleaseComObject(manager); Marshal.ReleaseComObject(device);
        }
        Marshal.ReleaseComObject(devices); Marshal.ReleaseComObject(enumerator);
    }

    // --- De l'identifiant du lecteur à son processus ------------------------

    static bool Belongs(uint pid)
    {
        var process = OpenProcess(0x1000, false, pid); // Lecture limitée : suffit même pour une app lancée en administrateur.
        if (process == 0) return false;
        try
        {
            var text = stackalloc char[1024];
            var length = 1024;
            // Application du Microsoft Store : « Famille!Application ».
            if (GetApplicationUserModelId(process, ref length, text) == 0 && new string(text).Split('!')[0].Equals(_app.Split('!')[0], StringComparison.OrdinalIgnoreCase)) return true;
            length = 1024;
            if (!QueryFullProcessImageNameW(process, 0, text, ref length)) return false;
            var path = new string(text, 0, length);
            if (_exe == "") return Path.GetFileNameWithoutExtension(path).Equals(Path.GetFileNameWithoutExtension(_app), StringComparison.OrdinalIgnoreCase);
            if (path.Equals(_exe, StringComparison.OrdinalIgnoreCase)) return true;
            // Site installé comme application : son raccourci lance chrome_proxy.exe, mais c'est chrome.exe qui joue.
            return _exe.EndsWith("_proxy.exe", StringComparison.OrdinalIgnoreCase) && path.Equals(_exe[..^"_proxy.exe".Length] + ".exe", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Certains navigateurs s'annoncent avec un code (« F0DC299D… ») : le menu Démarrer sait quel programme c'est.</summary>
    static string Executable(string app)
    {
        if (app == "") return "";
        object? item = null;
        try
        {
            var id = typeof(IShellItem2).GUID;
            SHCreateItemFromParsingName(@"shell:AppsFolder\" + app, 0, ref id, out item);
            var key = new PropertyKey { Format = new("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), Id = 2 }; // System.Link.TargetParsingPath
            ((IShellItem2)item).GetString(ref key, out var path);
            return path;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or IOException or ArgumentException) { return ""; } // Absent du menu Démarrer.
        finally { if (item != null) Marshal.ReleaseComObject(item); }
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Format; public uint Id; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    static extern void SHCreateItemFromParsingName(string name, nint context, ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object item);
    [DllImport("kernel32.dll")] static extern nint OpenProcess(uint access, bool inherit, uint pid);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(nint h);
    [DllImport("kernel32.dll")] static extern bool QueryFullProcessImageNameW(nint process, uint flags, char* path, ref int length);
    [DllImport("kernel32.dll")] static extern int GetApplicationUserModelId(nint process, ref int length, char* id);

    // --- Interfaces de Windows ----------------------------------------------
    // L'ordre des méthodes est celui de Windows : même inutilisées, elles doivent rester.

    [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem2
    {
        void BindToHandler(); void GetParent(); void GetDisplayName(); void GetAttributes(); void Compare();
        void GetPropertyStore(); void GetPropertyStoreWithCreateObject(); void GetPropertyStoreForKeys(); void GetPropertyDescriptionList();
        void Update(); void GetProperty(); void GetCLSID(); void GetFileTime(); void GetInt32();
        void GetString(ref PropertyKey key, [MarshalAs(UnmanagedType.LPWStr)] out string value);
    }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator { void EnumAudioEndpoints(int flow, int states, out IMMDeviceCollection devices); }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection { void GetCount(out uint count); void Item(uint index, out IMMDevice device); }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice { void Activate(ref Guid id, int context, nint options, [MarshalAs(UnmanagedType.IUnknown)] out object result); }

    [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionManager2 { void GetAudioSessionControl(); void GetSimpleAudioVolume(); void GetSessionEnumerator(out IAudioSessionEnumerator sessions); }

    [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionEnumerator { void GetCount(out int count); void GetSession(int index, [MarshalAs(UnmanagedType.IUnknown)] out object session); }

    [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioSessionControl2
    {
        void GetState(out int state); void GetDisplayName(); void SetDisplayName(); void GetIconPath(); void SetIconPath();
        void GetGroupingParam(); void SetGroupingParam(); void RegisterAudioSessionNotification(); void UnregisterAudioSessionNotification();
        void GetSessionIdentifier(); void GetSessionInstanceIdentifier(); void GetProcessId(out uint pid);
    }

    [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ISimpleAudioVolume
    {
        void SetMasterVolume(float level, nint context); void GetMasterVolume(out float level);
        void SetMute([MarshalAs(UnmanagedType.Bool)] bool muted, nint context); void GetMute([MarshalAs(UnmanagedType.Bool)] out bool muted);
    }
}
