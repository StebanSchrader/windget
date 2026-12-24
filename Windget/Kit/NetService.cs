using System.Net.Http;
using Microsoft.UI.Dispatching;

namespace Windget.Kit;

/// <summary>Réponses JSON partagées entre widgets : deux widgets sur la même adresse ne font qu'une requête.</summary>
sealed class NetService
{
    const int MaxBytes = 2_000_000, MaxEntries = 100;
    static readonly TimeSpan Retry = TimeSpan.FromMinutes(1);

    public sealed class Entry
    {
        public string? Text; public string? Error; public int Version;
        public DateTime Due; public bool Loading;
    }

    static NetService? _shared;
    public static NetService Shared => _shared ??= new();

    // Pas de redirection : elle pourrait mener à un site que le widget n'a pas le droit de contacter.
    readonly HttpClient _http = new(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = System.Net.DecompressionMethods.All })
    { Timeout = TimeSpan.FromSeconds(15), MaxResponseContentBufferSize = MaxBytes };
    readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    readonly Dictionary<string, Entry> _entries = [];

    public event Action? Changed;

    NetService() => _http.DefaultRequestHeaders.UserAgent.ParseAdd("Windget/0.1");

    /// <summary>Rend ce qu'on a déjà, et lance une requête si c'est périmé.</summary>
    public Entry Get(Uri url, TimeSpan refresh)
    {
        var key = url.AbsoluteUri;
        if (!_entries.TryGetValue(key, out var e))
        {
            if (_entries.Count >= MaxEntries) _entries.Remove(_entries.MinBy(x => x.Value.Due).Key);
            _entries[key] = e = new Entry();
        }
        if (!e.Loading && DateTime.UtcNow >= e.Due) Load(url, e, refresh);
        return e;
    }

    async void Load(Uri url, Entry e, TimeSpan refresh)
    {
        e.Loading = true;
        try
        {
            using var response = await _http.GetAsync(url);
            response.EnsureSuccessStatusCode();
            e.Text = await response.Content.ReadAsStringAsync();
            e.Error = null;
            e.Due = DateTime.UtcNow + refresh;
        }
        catch (Exception x)
        {
            // On garde l'ancienne réponse : mieux vaut une météo d'il y a une heure que rien.
            e.Error = x is TaskCanceledException ? "Délai dépassé" : x.Message;
            e.Due = DateTime.UtcNow + Retry;
        }
        e.Version++;
        e.Loading = false;
        _ui.TryEnqueue(() => Changed?.Invoke());
    }
}
