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
    static void Main(string[] args)
    {
        if (args.Contains("--unregister")) { ShellMenu.Unregister(); return; }
        GalleryAtStart = args.Contains("--gallery");

        // Vérifié avant de charger l'interface : le clic droit du bureau répond ainsi sans attendre.
        using var single = new Mutex(true, @"Local\Windget.SingleInstance", out var first);
        if (!first)
        {
            if (!GalleryAtStart) return;
            // L'autre instance est peut-être encore en train de démarrer.
            nint other = 0;
            for (var i = 0; i < 50 && (other = Native.FindWindowW("Windget.Watcher", null)) == 0; i++) Thread.Sleep(100);
            if (other == 0) return;
            Native.GetWindowThreadProcessId(other, out var pid);
            Native.AllowSetForegroundWindow(pid);
            Native.PostMessageW(other, OpenGallery, 0, 0);
            return;
        }

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Application.Start(p =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }
}
