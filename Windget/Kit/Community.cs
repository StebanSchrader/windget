using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Windget.Kit;

/// <summary>Widget publié sur GitHub. Le manifeste est absent quand l'adresse vient d'un lien collé.</summary>
public sealed record CommunityWidget(string Repo, Manifest? Manifest, Uri? Preview, int Stars, DateTime Pushed)
{
    public string Id => Community.IdOf(Repo);
    public string Owner => Repo.Split('/')[0];
    public string Name => Manifest?.Name ?? Repo.Split('/')[1];
}

/// <summary>Widget téléchargé mais pas encore installé : c'est exactement ce contenu que l'utilisateur accepte.</summary>
public sealed record Package(string Repo, string Commit, Manifest Manifest, IReadOnlyDictionary<string, byte[]> Files);

/// <summary>Erreur dont le message peut être montré tel quel.</summary>
public sealed class CommunityException(string message) : Exception(message);

/// <summary>
/// Widgets de la communauté, sans compte ni serveur : l'app cherche elle-même les dépôts GitHub publics qui portent
/// le tag, et ne contacte GitHub que lorsque la galerie est ouverte.
/// </summary>
public static partial class Community
{
    public const string Topic = "windget-widget";
    const string SourceFile = ".windget.json";
    const int MaxDownload = 10_000_000, MaxUnpacked = 20_000_000, MaxFiles = 200;
    static readonly TimeSpan Fresh = TimeSpan.FromMinutes(10);
    static readonly HashSet<string> Allowed = new(StringComparer.OrdinalIgnoreCase) { ".js", ".mjs", ".json", ".png", ".jpg", ".jpeg", ".gif", ".webp" };

    // Pas de redirection : tout doit venir des adresses de GitHub écrites ici.
    static readonly HttpClient Http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = MaxDownload };

    /// <summary>GitHub ne rend que cent dépôts par recherche.</summary>
    const int PageSize = 100;

    static List<CommunityWidget>? _known;
    static bool _more;
    static DateTime _read;
    static readonly Dictionary<string, (DateTime Read, List<CommunityWidget> Found)> Searches = [];

    static readonly Version Current = typeof(Community).Assembly.GetName().Version!;

    public static string Folder { get; } = Path.Combine(AppContext.BaseDirectory, "communaute");

    static Community() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("Windget/0.1");

    // --- Recherche ----------------------------------------------------------

    /// <summary>Une recherche GitHub, puis un manifeste par dépôt. Le résultat sert pendant dix minutes.</summary>
    public static async Task<List<CommunityWidget>> List()
    {
        if (_known != null && DateTime.UtcNow - _read < Fresh) return _known;
        (_known, var total) = await Ask("");
        _more = total > PageSize;
        _read = DateTime.UtcNow;
        return _known;
    }

    /// <summary>
    /// Demande à GitHub les widgets dont le dépôt, la description ou le README contient ces mots. Inutile, donc vide,
    /// tant que <see cref="List"/> les connaît tous.
    /// </summary>
    public static async Task<List<CommunityWidget>> Search(string text)
    {
        // Seulement des mots : « user:… » ou des guillemets changeraient le sens de la recherche.
        var words = Words().Replace(text, " ").Trim().ToLowerInvariant();
        if (!_more || words.Length < 2 || words.Length > 100) return [];
        if (Searches.TryGetValue(words, out var known) && DateTime.UtcNow - known.Read < Fresh) return known.Found;
        var (found, _) = await Ask(Uri.EscapeDataString(words) + "+in:name,description,readme+");
        Searches[words] = (DateTime.UtcNow, found);
        return found;
    }

    static async Task<(List<CommunityWidget> Found, int Total)> Ask(string terms)
    {
        using var answer = JsonDocument.Parse(await Get($"https://api.github.com/search/repositories?q={terms}topic:{Topic}&sort=stars&per_page={PageSize}"));
        using var slots = new SemaphoreSlim(8);
        var found = await Task.WhenAll(answer.RootElement.GetProperty("items").EnumerateArray().Select(r => (
            Repo: r.GetProperty("full_name").GetString()!, Branch: r.GetProperty("default_branch").GetString()!,
            Stars: r.GetProperty("stargazers_count").GetInt32(), Pushed: r.GetProperty("pushed_at").GetDateTime())).ToList().Select(async r =>
        {
            await slots.WaitAsync();
            try
            {
                var root = $"https://raw.githubusercontent.com/{r.Repo}/{Uri.EscapeDataString(r.Branch)}/";
                // Un dépôt qui porte le tag sans être un widget valable n'apparaît pas.
                if (Manifest.Parse(System.Text.Encoding.UTF8.GetString(await Get(root + "manifest.json"))) is not { } m || Problem(m) != null) return null;
                return new CommunityWidget(r.Repo, m, PreviewPath().IsMatch(m.Preview) ? new Uri(root + m.Preview) : null, r.Stars, r.Pushed);
            }
            catch (CommunityException) { return null; }
            finally { slots.Release(); }
        }));
        return (found.OfType<CommunityWidget>().ToList(), answer.RootElement.GetProperty("total_count").GetInt32());
    }

    /// <summary>« github.com/auteur/widget » collé dans la recherche.</summary>
    public static CommunityWidget? FromLink(string text) =>
        Link().Match(text.Trim()) is { Success: true } m ? new CommunityWidget($"{m.Groups[1].Value}/{TrimGit(m.Groups[2].Value)}", null, null, 0, default) : null;

    static string TrimGit(string name) => name.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;

    static async Task<byte[]> Get(string address)
    {
        try
        {
            using var response = await Http.GetAsync(address);
            if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) throw new CommunityException("GitHub demande de patienter une minute.");
            if (response.StatusCode == HttpStatusCode.NotFound) throw new CommunityException("Ce dépôt est introuvable sur GitHub.");
            if (!response.IsSuccessStatusCode) throw new CommunityException($"GitHub a répondu par une erreur ({(int)response.StatusCode}).");
            return await response.Content.ReadAsByteArrayAsync();
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        {
            throw new CommunityException(e is HttpRequestException { HttpRequestError: HttpRequestError.ConfigurationLimitExceeded } ? "Ce widget est trop gros." : "GitHub est injoignable. Vérifie ta connexion.");
        }
    }

    // --- Téléchargement et contrôle -----------------------------------------

    public static async Task<Package> Download(string repo)
    {
        var zip = await Get($"https://codeload.github.com/{repo}/zip/HEAD");
        return await Task.Run(() => Unpack(repo, zip));
    }

    /// <summary>Ne garde que les scripts et les images. Rien n'est encore écrit sur le disque.</summary>
    public static Package Unpack(string repo, byte[] zip)
    {
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip));
            var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            long total = 0;
            foreach (var entry in archive.Entries)
            {
                // GitHub met tout dans un premier dossier « widget-abc123/ ».
                var path = entry.FullName[(entry.FullName.IndexOf('/') + 1)..];
                if (!SafePath().IsMatch(path) || !Allowed.Contains(Path.GetExtension(path))) continue;
                if (files.Count >= MaxFiles) throw new CommunityException("Ce widget contient trop de fichiers.");
                using var from = entry.Open();
                using var to = new MemoryStream();
                // La taille annoncée peut mentir : on compte ce qui sort vraiment.
                var buffer = new byte[81920];
                for (int n; (n = from.Read(buffer)) > 0; to.Write(buffer, 0, n))
                    if ((total += n) > MaxUnpacked) throw new CommunityException("Ce widget est trop gros.");
                files[path] = to.ToArray();
            }
            if (!files.TryGetValue("manifest.json", out var text) || Manifest.Parse(System.Text.Encoding.UTF8.GetString(text)) is not { } m)
                throw new CommunityException("Ce dépôt ne contient pas de widget valable : son manifest.json manque ou est incorrect.");
            if (Problem(m) is { } problem) throw new CommunityException(problem);
            if (TooRecent(m)) throw new CommunityException($"Ce widget demande Windget {m.Windget}, et tu as la version {Current.ToString(3)}. Mets Windget à jour, puis réessaie.");
            if (!files.ContainsKey(m.Main)) throw new CommunityException($"Le fichier « {m.Main} » manque dans ce widget.");
            return new Package(repo, Commit().IsMatch(archive.Comment) ? archive.Comment : "", m, files);
        }
        catch (InvalidDataException) { throw new CommunityException("Le téléchargement est abîmé. Réessaie."); }
    }

    /// <summary>Ce qui interdit un widget de la communauté, ou null.</summary>
    static string? Problem(Manifest m) =>
        m.Permissions.Contains("server") ? "Ce widget demande l'accès à tes serveurs, interdit aux widgets de la communauté."
        : m.Permissions.FirstOrDefault(p => Describe(p) == null) is { } p ? $"Ce widget demande un accès inconnu : « {p} »."
        : m.Windget == "" ? "Ce widget n'indique pas la version de Windget qu'il demande."
        : null;

    /// <summary>Le widget se sert de fonctions que cette version de l'app n'a pas.</summary>
    public static bool TooRecent(Manifest m) => Version.TryParse(m.Windget, out var needed) && needed > Current;

    /// <summary>Permission en clair, ou null si elle est inconnue.</summary>
    public static string? Describe(string permission) => permission switch
    {
        "media" => "Voir et contrôler la musique en cours, volume compris",
        "system" => "Voir la batterie, l'activité du PC et le nom de tes appareils Bluetooth",
        _ when Uri.TryCreate(permission, UriKind.Absolute, out var u) && u.Scheme == "https" && u.UserInfo == "" && u.GetLeftPart(UriPartial.Authority).Equals(permission.TrimEnd('/'), StringComparison.OrdinalIgnoreCase)
            => $"Échanger des données avec {u.IdnHost}{(u.IsDefaultPort ? "" : $":{u.Port}")}",
        _ => null,
    };

    // --- Installation -------------------------------------------------------

    sealed record Source(string Repo, string Commit, DateTime Installed);

    /// <summary>L'identifiant vient du dépôt, pas du manifeste : un widget ne peut pas se faire passer pour un autre.</summary>
    public static string IdOf(string repo) => $"github:{repo.ToLowerInvariant()}";
    static string FolderOf(string repo) => Path.Combine(Folder, repo.ToLowerInvariant().Replace('/', '@'));

    static Source? SourceOf(string folder)
    {
        try { return JsonSerializer.Deserialize<Source>(File.ReadAllText(Path.Combine(folder, SourceFile))); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Dépôt d'un widget installé, ou null.</summary>
    public static string? RepoOf(string folder) => SourceOf(folder)?.Repo;
    public static bool Installed(CommunityWidget w) => SourceOf(FolderOf(w.Repo)) != null;
    public static bool Outdated(CommunityWidget w) => SourceOf(FolderOf(w.Repo)) is { } s && w.Pushed > s.Installed;

    public static void Install(Package p)
    {
        var folder = FolderOf(p.Repo);
        try
        {
            Directory.CreateDirectory(folder);
            foreach (var old in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                if (!p.Files.ContainsKey(Path.GetRelativePath(folder, old).Replace('\\', '/'))) File.Delete(old);
            foreach (var (path, data) in p.Files)
            {
                var file = Path.Combine(folder, path);
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllBytes(file, data);
            }
            // En dernier : sans ce fichier, une installation interrompue n'est pas prise en compte.
            File.WriteAllText(Path.Combine(folder, SourceFile), JsonSerializer.Serialize(new Source(p.Repo, p.Commit, DateTime.UtcNow)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { throw new CommunityException("Impossible d'enregistrer le widget sur le disque."); }
    }

    public static void Uninstall(string repo)
    {
        var folder = FolderOf(repo);
        try
        {
            File.Delete(Path.Combine(folder, SourceFile)); // D'abord : même si la suite échoue, il n'est plus installé.
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    [GeneratedRegex(@"[^\w-]+")]
    private static partial Regex Words();
    [GeneratedRegex(@"^(?:https?://)?(?:www\.)?github\.com/([A-Za-z0-9-]{1,39})/([A-Za-z0-9._-]{0,99}[A-Za-z0-9_-])(?:[/?#].*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex Link();
    /// <summary>Chemins simples : pas de « .. », de fichier caché, de lecteur ni de flux NTFS.</summary>
    [GeneratedRegex(@"^(?:[\w-][\w. -]*/)*[\w-][\w. -]*\z")]
    private static partial Regex SafePath();
    [GeneratedRegex(@"^(?:[\w-][\w.-]*/)*[\w-][\w.-]*\.(?:png|jpe?g|webp)\z", RegexOptions.IgnoreCase)]
    private static partial Regex PreviewPath();
    [GeneratedRegex(@"^[0-9a-f]{40,64}\z")]
    private static partial Regex Commit();
}
