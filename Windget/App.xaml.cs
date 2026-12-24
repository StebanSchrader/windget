using Microsoft.UI.Xaml;

namespace Windget;

public partial class App : Application
{
    WidgetManager? _manager;

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Un redémarrage de l'Explorateur peut détruire toutes nos fenêtres : l'app doit y survivre.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        ShellMenu.Register();
        Startup.EnableOnce();
        _manager = new WidgetManager();
        _manager.Start();
    }
}
