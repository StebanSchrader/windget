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

    /// <summary>L'entrée d'une autre copie de l'app est laissée.</summary>
    public static void Unregister()
    {
        using (var key = Registry.CurrentUser.OpenSubKey(Key))
            if (key == null || !string.Equals(key.GetValue("Icon") as string, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return;
        Registry.CurrentUser.DeleteSubKeyTree(Key, throwOnMissingSubKey: false);
    }
}
