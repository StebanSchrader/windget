using Microsoft.Win32;

namespace Windget;

/// <summary>Lancement avec Windows. Activé au premier démarrage de l'app, puis au choix de l'utilisateur.</summary>
static class Startup
{
    const string Key = @"Software\Microsoft\Windows\CurrentVersion\Run", Name = "Windget";
    static readonly string Chosen = Path.Combine(AppContext.BaseDirectory, "startup-chosen");
    static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool Enabled
    {
        get { using var k = Registry.CurrentUser.OpenSubKey(Key); return k?.GetValue(Name) is string s && s == Command; }
        set
        {
            using var k = Registry.CurrentUser.CreateSubKey(Key);
            if (value) k.SetValue(Name, Command); else k.DeleteValue(Name, throwOnMissingValue: false);
            File.WriteAllText(Chosen, "");
        }
    }

    /// <summary>À la désinstallation. L'entrée d'une autre copie de l'app est laissée.</summary>
    public static void Unregister()
    {
        if (!Enabled) return;
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        k.DeleteValue(Name, throwOnMissingValue: false);
    }

    public static void EnableOnce()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(Key);
            // Si l'app a changé de dossier, l'ancienne adresse est mise à jour.
            if (!File.Exists(Chosen) || k?.GetValue(Name) is string s && s != Command) Enabled = true;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or IOException or System.Security.SecurityException) { }
    }
}
