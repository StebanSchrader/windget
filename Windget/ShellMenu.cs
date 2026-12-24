using Microsoft.Win32;

namespace Windget;

/// <summary>Entrée « Ajouter un widget » de l'ancien menu clic droit, quand celle du menu moderne n'est pas installée. « Windget.exe --unregister » la retire.</summary>
static class ShellMenu
{
    const string Key = @"Software\Classes\DesktopBackground\Shell\Windget";

    public static void Register()
    {
        if (File.Exists(Path.Combine(AppContext.BaseDirectory, "modern-menu"))) return;
        try
        {
            var exe = Environment.ProcessPath!;
            using var key = Registry.CurrentUser.CreateSubKey(Key);
            key.SetValue("", "Ajouter un widget");
            key.SetValue("Icon", exe);
            using var command = key.CreateSubKey("command");
            command.SetValue("", $"\"{exe}\" --gallery");
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
    }

    public static void Unregister() => Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
}
