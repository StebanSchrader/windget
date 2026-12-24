using System.Diagnostics;

namespace Windget;

/// <summary>Page « Créer un widget », avec le guide AGENTS.md à donner à une IA.</summary>
public static class CreatePage
{
    /// <summary>GitHub Pages publie le dossier docs/ du dépôt.</summary>
    public static void Open() => Browse("https://stebanschrader.github.io/windget/");

    /// <summary>Ouvre une adresse dans le navigateur de l'utilisateur.</summary>
    public static void Browse(string address)
    {
        try { Process.Start(new ProcessStartInfo(address) { UseShellExecute = true })?.Dispose(); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
