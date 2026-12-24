using System.Globalization;
using System.Text;
using System.Text.Json;
using Windget.Widgets;

namespace Windget;

/// <param name="App">Application d'origine, affichée dans la galerie et prise en compte par la recherche.</param>
/// <param name="Repo">Dépôt GitHub d'un widget de la communauté.</param>
public sealed record WidgetInfo(string Id, string Name, string App, Func<IWidget> Create, string? Repo = null);

/// <summary>Widgets disponibles et derniers widgets ajoutés.</summary>
public static class Catalog
{
    const int MaxRecents = 3;
    static readonly string RecentsFile = Path.Combine(AppContext.BaseDirectory, "recents.json");

    /// <summary>Widgets que l'utilisateur écrit lui-même.</summary>
    static readonly string Own = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Windget Widgets");

    public static List<WidgetInfo> All { get; private set; } = Scan();

    /// <summary>À appeler quand un widget a pu être ajouté ou retiré du disque.</summary>
    public static void Refresh() => All = Scan();

    /// <summary>Le premier gagne : un widget ne peut pas remplacer un de ceux livrés avec l'app.</summary>
    static List<WidgetInfo> Scan() => new[] { new WidgetInfo("clock", "Horloge", "Windget", () => new ClockWidget()) }
        .Concat(Kit.Manifest.Scan(Path.Combine(AppContext.BaseDirectory, "galerie")))
        .Concat(Kit.Manifest.Scan(Kit.Community.Folder, community: true))
        .Concat(Kit.Manifest.Scan(Own))
        .DistinctBy(w => w.Id).ToList();

    public static WidgetInfo? Find(string id) => All.FirstOrDefault(w => w.Id == id);

    public static List<WidgetInfo> Recents()
    {
        try { return (JsonSerializer.Deserialize<List<string>>(File.ReadAllText(RecentsFile)) ?? []).Select(Find).OfType<WidgetInfo>().ToList(); }
        catch (Exception e) when (e is IOException or JsonException) { return []; }
    }

    public static void Used(WidgetInfo info)
    {
        var ids = Recents().Select(w => w.Id).Where(id => id != info.Id).Prepend(info.Id).Take(MaxRecents);
        try { File.WriteAllText(RecentsFile, JsonSerializer.Serialize(ids)); } catch (IOException) { }
    }

    /// <summary>Cherche chaque mot dans le nom et l'application, sans tenir compte des accents ni des majuscules.</summary>
    public static List<WidgetInfo> Search(string query)
    {
        return All.Where(w => Matches(query, $"{w.Name} {w.App}")).OrderBy(w => w.Name, StringComparer.CurrentCulture).ToList();
    }

    public static bool Matches(string query, string text) =>
        Plain(query).Split(' ', StringSplitOptions.RemoveEmptyEntries).All(Plain(text).Contains);

    static string Plain(string s) => string.Concat(s.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)).ToLowerInvariant();
}
