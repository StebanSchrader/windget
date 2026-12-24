using System.Text;
using System.Text.Json;

namespace Windget;

/// <summary>Lit et écrit layout.json sans jamais perdre la dernière bonne version, gardée dans layout.json.bak.</summary>
public sealed class LayoutStore(string path)
{
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

    readonly string _backup = path + ".bak", _damaged = path + ".damaged";
    bool _unread; // Fichier présent mais resté verrouillé au chargement : son contenu n'est pas à l'écran.

    public List<WidgetState> Load()
    {
        var text = Read(path);
        _unread = text == null && File.Exists(path);
        var states = Parse(text);
        if (states == null)
        {
            if (text != null) KeepDamaged();
            states = Parse(Read(_backup)) ?? [];
        }
        var good = new List<WidgetState>();
        foreach (var s in states)
        {
            if (s?.Type == null) continue;
            s.Settings ??= [];
            foreach (var (key, value) in s.Settings) if (value == null) s.Settings.Remove(key);
            if (s.Slot.Screen == null) s.Slot = s.Slot with { Screen = "" };
            good.Add(s);
        }
        return good;
    }

    public void Save(IEnumerable<WidgetState> states)
    {
        var json = JsonSerializer.Serialize(states, Indented);
        var old = Read(path);
        if (old == json) return;
        if (old == null && File.Exists(path)) return; // Illisible pour l'instant : on n'écrase pas sans savoir.
        if (old != null)
        {
            var valid = Parse(old) != null;
            if (_unread || !valid) KeepDamaged();
            if (valid) Write(_backup, old);
        }
        if (Write(path, json)) _unread = false;
    }

    void KeepDamaged() => Try(() => File.Copy(path, _damaged, overwrite: true));

    static List<WidgetState?>? Parse(string? text)
    {
        try { return text == null ? null : JsonSerializer.Deserialize<List<WidgetState?>>(text); }
        catch (JsonException) { return null; }
    }

    static string? Read(string file)
    {
        string? text = null;
        if (File.Exists(file)) Try(() => text = File.ReadAllText(file));
        return text;
    }

    /// <summary>Le renommage est atomique : une coupure laisse l'ancien fichier ou le nouveau, jamais un mélange.</summary>
    static bool Write(string file, string text)
    {
        var temp = file + ".tmp";
        var done = Try(() =>
        {
            using (var f = File.Create(temp)) { f.Write(Encoding.UTF8.GetBytes(text)); f.Flush(flushToDisk: true); }
            File.Move(temp, file, overwrite: true);
        });
        if (!done) Try(() => File.Delete(temp));
        return done;
    }

    /// <summary>Un antivirus ou une synchronisation peut tenir le fichier un instant : on insiste un peu.</summary>
    static bool Try(Action action)
    {
        for (var left = 3; ; left--)
        {
            try { action(); return true; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { if (left == 0) return false; }
            Thread.Sleep(40);
        }
    }
}
