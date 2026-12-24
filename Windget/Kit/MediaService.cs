using System.Runtime.InteropServices.WindowsRuntime;
using System.Security.Cryptography;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Control;
using Windows.Storage.Streams;
using Session = Windows.Media.Control.GlobalSystemMediaTransportControlsSession;

namespace Windget.Kit;

/// <summary>Musique en cours, telle que Windows la connaît : navigateurs, Spotify et la plupart des lecteurs.</summary>
sealed class MediaService
{
    static MediaService? _shared;
    public static MediaService Shared => _shared ??= new();

    readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    readonly DispatcherQueueTimer _debounce;
    GlobalSystemMediaTransportControlsSessionManager? _manager;
    Session? _session;
    string _coverHash = "";
    int _version;
    TimeSpan _position, _duration;
    DateTimeOffset _positionAt;

    public event Action? Changed;
    public bool Active { get; private set; }
    /// <summary>Identifiant Windows de l'application qui joue.</summary>
    public string App { get; private set; } = "";
    public bool Playing { get; private set; }
    public bool CanNext { get; private set; }
    public bool CanPrevious { get; private set; }
    public string Title { get; private set; } = "";
    public string Artist { get; private set; } = "";
    public BitmapImage? Cover { get; private set; }
    /// <summary>Change avec la pochette, pour que les widgets sachent la redessiner.</summary>
    public int CoverVersion { get; private set; }
    /// <summary>Couleur tirée de la pochette, assez sombre pour porter du texte blanc.</summary>
    public string Color { get; private set; } = "#2b2b2b";
    public double Duration => _duration.TotalSeconds;

    public double Position
    {
        get
        {
            // Les lecteurs ne donnent leur position que de temps en temps : on avance nous-mêmes entre deux.
            var p = _position + (Playing ? DateTimeOffset.Now - _positionAt : TimeSpan.Zero);
            return Math.Clamp(p.TotalSeconds, 0, Math.Max(0, Duration));
        }
    }

    MediaService()
    {
        // Un changement de titre arrive en plusieurs événements, parfois avec l'ancienne pochette au début.
        _debounce = _ui.CreateTimer();
        _debounce.Interval = TimeSpan.FromMilliseconds(120);
        _debounce.IsRepeating = false;
        _debounce.Tick += async (_, _) => await Refresh();
        Start();
    }

    async void Start()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            _manager.CurrentSessionChanged += (_, _) => Soon();
            await Refresh();
        }
        catch (Exception) { } // Service indisponible : le widget affiche « rien en lecture ».
    }

    void Soon() => _ui.TryEnqueue(() => { _debounce.Stop(); _debounce.Start(); });
    void OnMedia(Session s, MediaPropertiesChangedEventArgs e) => Soon();
    void OnPlayback(Session s, PlaybackInfoChangedEventArgs e) => Soon();
    void OnTimeline(Session s, TimelinePropertiesChangedEventArgs e) => Soon();

    async Task Refresh()
    {
        var version = ++_version;
        try
        {
            var current = _manager?.GetCurrentSession();
            if (!ReferenceEquals(current, _session))
            {
                if (_session != null) { _session.MediaPropertiesChanged -= OnMedia; _session.PlaybackInfoChanged -= OnPlayback; _session.TimelinePropertiesChanged -= OnTimeline; }
                _session = current;
                if (_session != null) { _session.MediaPropertiesChanged += OnMedia; _session.PlaybackInfoChanged += OnPlayback; _session.TimelinePropertiesChanged += OnTimeline; }
            }
            if (_session == null) { Active = Playing = false; App = ""; Title = Artist = ""; Cover = null; _coverHash = ""; Changed?.Invoke(); return; }

            var info = _session.GetPlaybackInfo();
            var time = _session.GetTimelineProperties();
            var media = await _session.TryGetMediaPropertiesAsync();
            var bytes = await Read(media.Thumbnail);
            if (version != _version) return;

            Active = true;
            App = _session.SourceAppUserModelId ?? "";
            Playing = info.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            CanNext = info.Controls.IsNextEnabled;
            CanPrevious = info.Controls.IsPreviousEnabled;
            Title = media.Title ?? ""; Artist = media.Artist ?? "";
            _position = time.Position; _duration = time.EndTime - time.StartTime;
            _positionAt = time.LastUpdatedTime.Year > 2000 ? time.LastUpdatedTime : DateTimeOffset.Now;

            var hash = bytes.Length == 0 ? "" : Convert.ToHexString(SHA1.HashData(bytes));
            if (hash != _coverHash)
            {
                _coverHash = hash;
                (Cover, Color) = bytes.Length == 0 ? (null, "#2b2b2b") : await Decode(bytes);
                CoverVersion++;
            }
        }
        catch (Exception) { Active = false; } // Le lecteur s'est fermé pendant la lecture.
        if (version == _version) Changed?.Invoke();
    }

    static async Task<byte[]> Read(IRandomAccessStreamReference? source)
    {
        if (source == null) return [];
        using var stream = await source.OpenReadAsync();
        if (stream.Size is 0 or > 20_000_000) return [];
        var buffer = new Windows.Storage.Streams.Buffer((uint)stream.Size);
        return (await stream.ReadAsync(buffer, buffer.Capacity, InputStreamOptions.None)).ToArray();
    }

    static async Task<(BitmapImage?, string)> Decode(byte[] bytes)
    {
        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(bytes.AsBuffer());
        stream.Seek(0);
        var decoder = await BitmapDecoder.CreateAsync(stream);
        var small = new BitmapTransform { ScaledWidth = 16, ScaledHeight = 16, InterpolationMode = BitmapInterpolationMode.Fant };
        var px = (await decoder.GetPixelDataAsync(BitmapPixelFormat.Rgba8, BitmapAlphaMode.Ignore, small, ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage)).DetachPixelData();
        double r = 0, g = 0, b = 0, total = 0;
        for (var i = 0; i + 3 < px.Length; i += 4)
        {
            // Les couleurs vives comptent plus que les gris, sinon tout finit marron.
            double weight = 8 + Math.Max(px[i], Math.Max(px[i + 1], px[i + 2])) - Math.Min(px[i], Math.Min(px[i + 1], px[i + 2]));
            r += px[i] * weight; g += px[i + 1] * weight; b += px[i + 2] * weight; total += weight;
        }
        r /= total; g /= total; b /= total;
        var dim = Math.Min(1, 85 / Math.Max(1, 0.299 * r + 0.587 * g + 0.114 * b));
        stream.Seek(0);
        var image = new BitmapImage { DecodePixelWidth = Math.Min(480, (int)decoder.PixelWidth) };
        await image.SetSourceAsync(stream);
        return (image, $"#{(int)(r * dim):x2}{(int)(g * dim):x2}{(int)(b * dim):x2}");
    }

    public async void Toggle() { try { if (_session != null) await _session.TryTogglePlayPauseAsync(); } catch (Exception) { } }
    public async void Next() { try { if (_session != null) await _session.TrySkipNextAsync(); } catch (Exception) { } }
    public async void Previous() { try { if (_session != null) await _session.TrySkipPreviousAsync(); } catch (Exception) { } }
}
