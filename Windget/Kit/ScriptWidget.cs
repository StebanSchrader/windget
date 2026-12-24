using System.Text.Json;
using Windget.Widgets;
using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Runtime;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using XamlGrid = Microsoft.UI.Xaml.Controls.Grid;

namespace Windget.Kit;

public sealed class Manifest
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string App { get; set; } = "";
    public string Type { get; set; } = "script";
    public string Main { get; set; } = "widget.js";
    public SizeSet Sizes { get; set; } = new();
    /// <summary>« media », « system », ou l'adresse d'un site : « https://api.exemple.com ».</summary>
    public string[] Permissions { get; set; } = [];
    public SettingField[] Settings { get; set; } = [];
    /// <summary>Image du dépôt montrée dans la galerie avant l'installation.</summary>
    public string Preview { get; set; } = "";
    /// <summary>Première version de Windget qui sait afficher ce widget, « 0.2 ». Obligatoire pour la communauté.</summary>
    public string Windget { get; set; } = "";

    public sealed class SizeSet
    {
        public int[] Min { get; set; } = [2, 2];
        public int[] Default { get; set; } = [2, 2];
        public int[] Max { get; set; } = [6, 6];
    }

    /// <summary>Manifeste valable, ou null. Il peut venir d'un inconnu : chaque champ est vérifié.</summary>
    public static Manifest? Parse(string text)
    {
        Manifest? m;
        try { m = JsonSerializer.Deserialize<Manifest>(text, JsonSerializerOptions.Web); }
        catch (JsonException) { return null; }
        if (m is not { Type: "script" } || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Name) || string.IsNullOrEmpty(m.Main)) return null;
        if (m.Sizes is not { Min: { Length: 2 } min, Default: { Length: 2 } size, Max: { Length: 2 } max }) return null;
        for (var i = 0; i < 2; i++) if (min[i] < 1 || size[i] < min[i] || max[i] < size[i] || max[i] > 50) return null;
        if (m.Permissions == null || m.Permissions.Contains(null!) || m.Settings == null) return null;
        if (m.Settings.Any(f => f is not { Key: not null, Label: not null } || f.Choices?.Any(c => c is not { Value: not null, Label: not null }) == true)) return null;
        if (m.Settings.DistinctBy(f => f.Key).Count() != m.Settings.Length) return null;
        m.App ??= ""; m.Preview ??= ""; m.Windget ??= "";
        if (m.Windget != "" && !Version.TryParse(m.Windget, out _)) return null;
        if (m.Main.StartsWith("./", StringComparison.Ordinal)) m.Main = m.Main[2..];
        return m;
    }

    /// <summary>Widgets valides d'un dossier. Un manifeste illisible est ignoré.</summary>
    /// <param name="community">Dossier des widgets installés depuis GitHub.</param>
    public static IEnumerable<WidgetInfo> Scan(string root, bool community = false)
    {
        if (!Directory.Exists(root)) yield break;
        foreach (var folder in Directory.GetDirectories(root))
        {
            Manifest? m = null;
            try { m = Parse(File.ReadAllText(Path.Combine(folder, "manifest.json"))); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            if (m == null) continue;
            var repo = community ? Community.RepoOf(folder) : null;
            if (community && repo == null) continue;
            yield return new WidgetInfo(repo == null ? m.Id : Community.IdOf(repo), m.Name, repo == null ? m.App : $"{m.App} · par {repo.Split('/')[0]}".TrimStart(' ', '·'), () => new ScriptWidget(folder, m), repo);
        }
    }
}

/// <summary>
/// Widget écrit en JavaScript et affiché avec de vrais contrôles Windows, sans navigateur.
/// Le script n'a accès qu'à ce que l'app lui donne : ni fichiers, ni réseau, ni .NET.
/// </summary>
public sealed class ScriptWidget : IWidget, IConfigurable
{
    // Côté JavaScript, chaque fonction ne fait que décrire un élément ; Renderer le dessine.
    const string Prelude = """
        (function (refreshIn, openSettings, json, hovered, server, media) {
          const box = (type) => (a, b) => Array.isArray(a) ? { ...b, type, children: a } : { ...a, type, children: b ?? [] };
          const w = {
            row: box("row"), column: box("column"), stack: box("stack"),
            text: (value, o) => ({ ...o, type: "text", value: String(value ?? "") }),
            icon: (name, o) => ({ ...o, type: "icon", name }),
            image: (src, o) => ({ ...o, type: "image", src }),
            button: (content, onClick, o) => ({ ...o, type: "button", onClick, children: [typeof content === "string" ? w.text(content) : content] }),
            progress: (value, max, o) => ({ ...o, type: "progress", value, max }),
            slider: (value, max, onChange, o) => ({ ...o, type: "slider", value, max, onChange }),
            spacer: () => ({ type: "spacer", grow: 1 }),
            canvas: (draw, o) => {
              const shapes = [], add = (shape) => (...p) => { shapes.push({ shape, o: typeof p.at(-1) === "object" ? p.pop() : {}, p }); };
              draw({ circle: add("circle"), rect: add("rect"), line: add("line"), text: add("text"), path: add("path") });
              return { ...o, type: "canvas", shapes };
            },
            update: () => refreshIn(0),
            refreshIn, openSettings,
            json: (url, o) => json(String(url), Number(o?.refresh ?? 900)),
            get hovered() { return hovered(); },
            server: (address) => server(String(address)),
          };
          if (media) {
            // Lus seulement si le widget s'en sert.
            const { volume, muted } = media;
            Object.defineProperties(media, { volume: { get: () => volume() }, muted: { get: () => muted() } });
            w.media = media;
          }
          return w;
        })
        """;

    readonly string _folder;
    readonly Manifest _manifest;
    readonly XamlGrid _view = new() { Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent) };
    readonly HoverTracker _hover = new();
    readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    readonly DispatcherQueueTimer _timer, _reload;
    readonly FileSystemWatcher _watcher;
    readonly bool _media, _system, _servers;
    ServerService.Server? _server;
    (ServerService.Server? Of, int Version, JsValue Value) _load;
    readonly HashSet<string> _hosts;
    readonly Dictionary<string, (int Version, JsValue Value)> _answers = [];
    Dictionary<string, string> _settings = [];
    DateTime _due = DateTime.MaxValue;
    readonly DispatcherQueueTimer _net;
    Renderer? _renderer;
    Engine? _engine;
    ObjectInstance? _w;
    JsValue? _render;
    Widgets.Size _size;
    /// <summary>_usesHover : le script a lu w.hovered, il faut donc le redessiner au passage de la souris.</summary>
    bool _queued, _stopped, _hovered, _usesHover;

    public string Name => _manifest.Name;
    public Widgets.Size DefaultSize => ToSize(_manifest.Sizes.Default);
    public Widgets.Size MinSize => ToSize(_manifest.Sizes.Min);
    public Widgets.Size MaxSize => ToSize(_manifest.Sizes.Max);
    public FrameworkElement View => _view;
    public IReadOnlyList<SettingField> Fields => _manifest.Settings;
    public Dictionary<string, string> Settings { get => _settings; set { _settings = value; Request(); } }
    public bool Preview { get; set; }
    public event Action? SettingsRequested;

    static Widgets.Size ToSize(int[] s) => new(s[0], s[1]);

    public ScriptWidget(string folder, Manifest manifest)
    {
        _folder = folder; _manifest = manifest;
        _size = DefaultSize;
        _media = manifest.Permissions.Contains("media");
        _system = manifest.Permissions.Contains("system");
        _servers = manifest.Permissions.Contains("server");
        _hosts = manifest.Permissions.Where(p => p.StartsWith("https://", StringComparison.Ordinal)).Select(p => p.TrimEnd('/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
        _net = _ui.CreateTimer(); _net.IsRepeating = false; _net.Tick += (_, _) => Request();
        _timer = _ui.CreateTimer(); _timer.IsRepeating = false; _timer.Tick += (_, _) => Render();
        _reload = _ui.CreateTimer(); _reload.IsRepeating = false; _reload.Interval = TimeSpan.FromMilliseconds(200); _reload.Tick += (_, _) => Load();
        _view.SizeChanged += (_, _) => Request();
        _hover.Track(_view, inside => { _hovered = inside; if (_usesHover) Request(); });
        if (_media) MediaService.Shared.Changed += Request;
        if (_servers) ServerService.Shared.Changed += Request;
        if (_hosts.Count > 0) NetService.Shared.Changed += Request;
        // Enregistrer un fichier du widget le recharge aussitôt.
        _watcher = new FileSystemWatcher(folder) { EnableRaisingEvents = true };
        _watcher.Changed += Touched; _watcher.Created += Touched; _watcher.Renamed += Touched;
        Load();
    }

    void Touched(object s, FileSystemEventArgs e) => _ui.TryEnqueue(() => { if (_stopped) return; _reload.Stop(); _reload.Start(); });

    void Load()
    {
        _render = null;
        _answers.Clear();
        _load = default;
        Run(() =>
        {
            _engine = new Engine(o => o.EnableModules(_folder).TimeoutInterval(TimeSpan.FromMilliseconds(500)).LimitMemory(64_000_000).LimitRecursion(256));
            _renderer = new Renderer(_folder, _hover, Call);
            var media = JsValue.Undefined;
            if (_media)
            {
                var m = new JsObject(_engine);
                m.Set("toggle", JsValue.FromObject(_engine, new Action(MediaService.Shared.Toggle)));
                m.Set("next", JsValue.FromObject(_engine, new Action(MediaService.Shared.Next)));
                m.Set("previous", JsValue.FromObject(_engine, new Action(MediaService.Shared.Previous)));
                m.Set("volume", JsValue.FromObject(_engine, new Func<double>(() => AudioService.GetVolume(MediaService.Shared.App))));
                m.Set("muted", JsValue.FromObject(_engine, new Func<bool>(() => AudioService.GetMuted(MediaService.Shared.App))));
                m.Set("setVolume", JsValue.FromObject(_engine, new Action<double>(v => AudioService.SetVolume(MediaService.Shared.App, v))));
                m.Set("toggleMute", JsValue.FromObject(_engine, new Action(() => AudioService.SetMuted(MediaService.Shared.App, !AudioService.GetMuted(MediaService.Shared.App)))));
                media = m;
            }
            _w = _engine.Invoke(_engine.Evaluate(Prelude), JsValue.FromObject(_engine, new Action<double>(RefreshIn)),
                JsValue.FromObject(_engine, new Action(() => SettingsRequested?.Invoke())), JsValue.FromObject(_engine, new Func<string, double, JsValue>(Json)),
                JsValue.FromObject(_engine, new Func<bool>(() => { _usesHover = true; return _hovered; })),
                JsValue.FromObject(_engine, new Func<string, JsValue>(Server)), media).AsObject();
            _render = _engine.Modules.Import("./" + _manifest.Main).Get("default");
            if (_render is not Jint.Native.Function.Function) throw new InvalidOperationException("Le widget doit faire « export default (w) => … »");
        });
        Request();
    }

    void Call(JsValue handler, JsValue[] args) { Run(() => _engine!.Invoke(handler, args)); Request(); }

    void RefreshIn(double ms)
    {
        if (ms <= 0) { Request(); return; }
        _timer.Stop();
        _timer.Interval = TimeSpan.FromMilliseconds(Math.Clamp(ms, 15, 86_400_000));
        _timer.Start();
    }

    /// <summary>Plusieurs demandes d'affilée ne donnent qu'un seul rendu.</summary>
    void Request()
    {
        if (_queued || _stopped) return;
        _queued = true;
        _ui.TryEnqueue(() => { _queued = false; Render(); });
    }

    void Render()
    {
        if (_stopped || _render == null || _w == null || _view.ActualWidth < 1) return;
        Run(() =>
        {
            _w.Set("cols", _size.W); _w.Set("rows", _size.H);
            _w.Set("width", _view.ActualWidth); _w.Set("height", _view.ActualHeight);
            _w.Set("preview", Preview);
            var settings = new JsObject(_engine!);
            foreach (var f in _manifest.Settings) settings.Set(f.Key, _settings.GetValueOrDefault(f.Key, ""));
            _w.Set("settings", settings);
            if (_media) Describe(_w.Get("media").AsObject());
            if (_system) _w.Set("system", DescribeSystem());
            _due = DateTime.MaxValue;
            Show(_renderer!.Build(_view.Children.Count == 1 ? _view.Children[0] : null, _engine!.Invoke(_render, _w)));
        });
    }

    /// <summary>w.json : { data, error }. Le widget est redessiné quand la réponse arrive, puis à chaque actualisation.</summary>
    JsValue Json(string address, double refresh)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var url) || !_hosts.Contains(url.GetLeftPart(UriPartial.Authority)))
            throw new InvalidOperationException($"Adresse non autorisée par le manifeste : {address}");
        var entry = NetService.Shared.Get(url, TimeSpan.FromSeconds(Math.Clamp(refresh, 60, 604_800)));

        if (!_answers.TryGetValue(url.AbsoluteUri, out var known) || known.Version != entry.Version)
        {
            var answer = new JsObject(_engine!);
            var error = entry.Error;
            try { if (entry.Text != null) answer.Set("data", new Jint.Native.Json.JsonParser(_engine!).Parse(entry.Text)); }
            catch (JavaScriptException) { error = "Réponse illisible"; }
            answer.Set("error", error ?? JsValue.Null);
            _answers[url.AbsoluteUri] = known = (entry.Version, answer);
        }
        if (!entry.Loading && entry.Due < _due)
        {
            _due = entry.Due;
            _net.Stop();
            _net.Interval = TimeSpan.FromMilliseconds(Math.Max(1000, (_due - DateTime.UtcNow).TotalMilliseconds + 200));
            _net.Start();
        }
        return known.Value;
    }

    void Follow(string? address)
    {
        if (_server?.Address == address) return;
        if (_server != null) ServerService.Shared.Release(_server);
        _server = address == null ? null : ServerService.Shared.Acquire(address);
    }

    /// <summary>w.server : { data, error }, redessiné à chaque mesure. L'adresse doit venir des réglages, donc de l'utilisateur.</summary>
    JsValue Server(string address)
    {
        if (!_servers) throw new InvalidOperationException("Le manifeste doit demander la permission « server »");
        if (!_settings.ContainsValue(address)) throw new InvalidOperationException("L'adresse du serveur doit venir des réglages du widget");
        var valid = ServerService.Valid(address);
        Follow(valid && !_stopped ? address : null);
        if (_server is { } known && _load.Of == known && _load.Version == known.Version) return _load.Value;

        var answer = new JsObject(_engine!);
        answer.Set("error", !valid ? "Adresse attendue : utilisateur@serveur" : _server?.Error ?? JsValue.Null);
        if (_server is not { } s) return answer;
        if (s.Ready)
        {
            var data = new JsObject(_engine!);
            data.Set("cpu", s.Cpu); data.Set("memory", s.Memory);
            data.Set("processes", new JsArray(_engine!, s.Processes.Select(p =>
            {
                var x = new JsObject(_engine!);
                x.Set("command", p.Command); x.Set("cpu", p.Cpu); x.Set("memory", p.Memory); x.Set("used", p.Used);
                return (JsValue)x;
            }).ToArray()));
            answer.Set("data", data);
        }
        _load = (s, s.Version, answer);
        return answer;
    }

    JsObject DescribeSystem()
    {
        var s = SystemService.Shared;
        s.Read();
        var o = new JsObject(_engine!);
        o.Set("battery", s.Battery); o.Set("charging", s.Charging);
        o.Set("cpu", s.Cpu); o.Set("memory", s.Memory);
        o.Set("devices", new JsArray(_engine!, s.Devices.Select(d =>
        {
            var x = new JsObject(_engine!);
            x.Set("name", d.Name); x.Set("level", d.Level); x.Set("approximate", d.Approximate);
            return (JsValue)x;
        }).ToArray()));
        return o;
    }

    static void Describe(ObjectInstance m)
    {
        var s = MediaService.Shared;
        m.Set("active", s.Active); m.Set("playing", s.Playing);
        m.Set("title", s.Title); m.Set("artist", s.Artist);
        m.Set("cover", s.Cover == null ? JsValue.Null : $"{Renderer.CoverSource}{s.CoverVersion}");
        m.Set("color", s.Color);
        m.Set("position", s.Position); m.Set("duration", s.Duration);
        m.Set("canNext", s.CanNext); m.Set("canPrevious", s.CanPrevious);
    }

    void Show(UIElement element)
    {
        if (_view.Children.Count == 1 && ReferenceEquals(_view.Children[0], element)) return;
        _view.Children.Clear();
        _view.Children.Add(element);
    }

    /// <summary>Une erreur du script s'affiche dans le widget et n'arrête jamais l'app.</summary>
    void Run(Action action)
    {
        try { action(); }
        catch (Exception e)
        {
            _timer.Stop();
            _render = null;
            var where = e is JavaScriptException js ? $" (ligne {js.Location.Start.Line})" : "";
            Show(new TextBlock { Text = $"Erreur dans {Name}{where}\n{e.Message}", FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(14) });
        }
    }

    public void Resize(Widgets.Size size) { if (size == _size) return; _size = size; Request(); }

    public void Stop()
    {
        _stopped = true;
        _timer.Stop(); _reload.Stop(); _net.Stop(); _watcher.Dispose();
        if (_media) MediaService.Shared.Changed -= Request;
        if (_servers) ServerService.Shared.Changed -= Request;
        Follow(null);
        if (_hosts.Count > 0) NetService.Shared.Changed -= Request;
    }
}
