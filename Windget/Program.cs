using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;

namespace Windget;

static class Program
{
    /// <summary>Message envoyé à l'instance déjà ouverte pour qu'elle affiche la galerie.</summary>
    public static readonly uint OpenGallery = Native.RegisterWindowMessageW("Windget.OpenGallery");
    public static bool GalleryAtStart { get; private set; }

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Contains("--unregister")) { ShellMenu.Unregister(); return 0; }
        // Demandés par l'installateur et le désinstallateur (voir setup/).
        if (args.Contains("--quit")) return QuitRunning() ? 0 : 1;
        if (args.Contains("--uninstall"))
        {
            var closed = QuitRunning();
            ShellMenu.Unregister();
            Startup.Unregister();
            return closed ? 0 : 1;
        }
        GalleryAtStart = args.Contains("--gallery");

        // Vérifié avant de charger l'interface : le clic droit du bureau répond ainsi sans attendre.
        using var single = new Mutex(true, @"Local\Windget.SingleInstance", out var first);
        if (!first)
        {
            if (!GalleryAtStart) return 0;
            // L'autre instance est peut-être encore en train de démarrer.
            nint other = 0;
            for (var i = 0; i < 50 && (other = Native.FindWindowW("Windget.Watcher", null)) == 0; i++) Thread.Sleep(100);
            if (other == 0) return 0;
            Native.GetWindowThreadProcessId(other, out var pid);
            Native.AllowSetForegroundWindow(pid);
            Native.PostMessageW(other, OpenGallery, 0, 0);
            return 0;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
        return 0;
    }

    /// <summary>Ferme proprement l'app ouverte depuis ce dossier, pour qu'elle rende les icônes à Windows. Une autre copie n'est pas touchée.</summary>
    static bool QuitRunning()
    {
        var window = Native.FindWindowW("Windget.Watcher", null);
        if (window == 0) return true;
        Native.GetWindowThreadProcessId(window, out var pid);
        try
        {
            using var app = System.Diagnostics.Process.GetProcessById((int)pid);
            if (!string.Equals(app.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return true;
            Native.PostMessageW(window, 0x10, 0, 0); // WM_CLOSE
            return app.WaitForExit(10_000);
        }
        catch (ArgumentException) { return true; } // Fermée entre-temps.
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { return false; }
    }
}
