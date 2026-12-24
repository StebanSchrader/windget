using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Microsoft.UI.Dispatching;

namespace Windget.Kit;

/// <summary>
/// Charge d'un serveur Linux, lue en SSH avec les clés de l'utilisateur. Une seule connexion par serveur reste ouverte
/// et la commande est fixe : un widget choisit le serveur dans ses réglages, jamais ce qui s'y exécute.
/// </summary>
sealed partial class ServerService
{
    // Les processus à 0 % partout sont retirés sur place, pour ne presque rien transférer.
    const string Command = "export LC_ALL=C; nproc; top -b -d 5 -w 200 -c | grep --line-buffered -Ev ' 0\\.0 +0\\.0 '";
    static readonly TimeSpan FrameEnd = TimeSpan.FromMilliseconds(400), Silence = TimeSpan.FromSeconds(30);

    /// <param name="Cpu">En pourcentage du serveur entier, tous cœurs compris.</param>
    /// <param name="Memory">En pourcentage de la mémoire du serveur.</param>
    /// <param name="Used">Mémoire occupée, en Mio.</param>
    public sealed record ServerProcess(string Command, double Cpu, double Memory, double Used);

    public sealed class Server(string address)
    {
        public readonly string Address = address;
        public readonly CancellationTokenSource Stop = new();
        public int Users, Version;
        public bool Ready;
        public string? Error;
        public double Cpu, Memory;
        public List<ServerProcess> Processes = [];
    }

    static ServerService? _shared;
    public static ServerService Shared => _shared ??= new();

    readonly DispatcherQueue _ui = DispatcherQueue.GetForCurrentThread();
    readonly Dictionary<string, Server> _servers = [];

    public event Action? Changed;

    /// <summary>« utilisateur@adresse », avec « :port » si besoin. Rien d'autre ne passe à ssh.</summary>
    [GeneratedRegex(@"^(?<target>[A-Za-z0-9_][A-Za-z0-9_.-]*@[A-Za-z0-9][A-Za-z0-9.-]*)(:(?<port>\d{1,5}))?$")]
    private static partial Regex AddressFormat();

    public static bool Valid(string address) => AddressFormat().IsMatch(address);

    /// <summary>Chaque Acquire demande un Release : la connexion se ferme avec son dernier widget.</summary>
    public Server Acquire(string address)
    {
        if (!_servers.TryGetValue(address, out var s))
        {
            _servers[address] = s = new Server(address);
            _ = Task.Run(() => Follow(s));
        }
        s.Users++;
        return s;
    }

    public void Release(Server s)
    {
        if (--s.Users > 0) return;
        _servers.Remove(s.Address);
        s.Stop.Cancel();
    }

    async Task Follow(Server s)
    {
        var failures = 0;
        while (!s.Stop.IsCancellationRequested)
        {
            var error = "Connexion impossible";
            var received = false;
            try { error = await Listen(s, () => received = true); }
            catch (OperationCanceledException) { }
            catch (Exception e) when (e is IOException or InvalidOperationException or System.ComponentModel.Win32Exception) { }
            if (s.Stop.IsCancellationRequested) return;
            Publish(s, () => { s.Error = error; s.Ready = false; });
            // Panne qui dure : on espace les essais, jusqu'à 5 minutes.
            failures = received ? 0 : Math.Min(failures + 1, 5);
            try { await Task.Delay(TimeSpan.FromSeconds(Math.Min(300, 10 * Math.Pow(2, failures))), s.Stop.Token); }
            catch (OperationCanceledException) { return; }
        }
    }

    /// <summary>Lit les mesures jusqu'à la coupure, et rend la raison de celle-ci.</summary>
    async Task<string> Listen(Server s, Action received)
    {
        var parts = AddressFormat().Match(s.Address);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "OpenSSH", "ssh.exe"))
        { CreateNoWindow = true, UseShellExecute = false, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        // Jamais de question : ni mot de passe, ni serveur inconnu accepté en silence. Aucune redirection vers ce PC.
        foreach (var o in new[] { "BatchMode=yes", "StrictHostKeyChecking=yes", "ConnectTimeout=15", "ServerAliveInterval=15", "ServerAliveCountMax=2", "ClearAllForwardings=yes", "ForwardAgent=no" })
        { start.ArgumentList.Add("-o"); start.ArgumentList.Add(o); }
        if (parts.Groups["port"].Success) { start.ArgumentList.Add("-p"); start.ArgumentList.Add(parts.Groups["port"].Value); }
        start.ArgumentList.Add("-T"); start.ArgumentList.Add(parts.Groups["target"].Value); start.ArgumentList.Add(Command);

        using var ssh = Process.Start(start)!;
        using var kill = s.Stop.Token.Register(() => Kill(ssh));
        var errors = ssh.StandardError.ReadToEndAsync();
        try
        {
            var cores = 1;
            var frame = new List<string>();
            var frames = 0;
            while (true)
            {
                var next = ssh.StandardOutput.ReadLineAsync();
                // top ne marque pas la fin d'une mesure : c'est le silence qui la donne.
                if (!next.IsCompleted && frame.Count > 0 && await Task.WhenAny(next, Task.Delay(FrameEnd)) != next)
                {
                    // La première mesure est une moyenne depuis le démarrage du serveur : on l'ignore.
                    if (++frames > 1 && Read(frame, cores) is var (cpu, memory, processes) && processes.Count > 0)
                    {
                        received();
                        Publish(s, () => { s.Cpu = cpu; s.Memory = memory; s.Processes = processes; s.Ready = true; s.Error = null; });
                    }
                    frame.Clear();
                }
                string? line;
                try { line = await next.WaitAsync(Silence); }
                catch (TimeoutException) { return "Le serveur ne répond plus"; }
                if (line == null) break;
                if (int.TryParse(line, out var n) && n > 0) cores = n; else frame.Add(line);
            }
            return Explain(await errors);
        }
        finally { Kill(ssh); }
    }

    static void Kill(Process p)
    {
        try { if (!p.HasExited) p.Kill(); }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception) { }
    }

    static string Explain(string error) =>
        error.Contains("Host key verification failed") || error.Contains("host key is known") ? "Serveur inconnu : connecte-toi une fois en SSH"
        : error.Contains("Permission denied") ? "Clé SSH refusée par le serveur"
        : error.Contains("Could not resolve") ? "Adresse introuvable"
        : "Connexion impossible";

    static (double Cpu, double Memory, List<ServerProcess> Processes) Read(List<string> lines, int cores)
    {
        double cpu = 0, total = 0, free = 0;
        var processes = new List<ServerProcess>();
        foreach (var line in lines)
        {
            if (line.StartsWith("%Cpu", StringComparison.Ordinal)) cpu = 100 - Before(line, "id");
            else if (line.StartsWith("MiB Mem", StringComparison.Ordinal)) total = Before(line, "total");
            else if (line.StartsWith("MiB Swap", StringComparison.Ordinal)) free = Before(line, "avail");
            else
            {
                // PID USER PR NI VIRT RES SHR S %CPU %MEM TIME+ COMMAND
                var f = line.Split(' ', 12, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (f.Length == 12 && int.TryParse(f[0], out _)) processes.Add(new(f[11], Number(f[8]) / cores, Number(f[9]), Mebibytes(f[5])));
            }
        }
        return (Math.Clamp(cpu, 0, 100), total > 0 ? Math.Clamp(100 * (1 - free / total), 0, 100) : 0, processes);
    }

    /// <summary>top écrit la mémoire en Kio, ou avec une unité quand le nombre est trop long : « 1.2g ».</summary>
    static double Mebibytes(string s) => s[^1] switch
    {
        'm' => Number(s[..^1]),
        'g' => Number(s[..^1]) * 1024,
        't' => Number(s[..^1]) * 1024 * 1024,
        _ => Number(s) / 1024,
    };

    static double Before(string line, string word) =>
        Regex.Match(line, $@"([\d.]+)\s+{word}\b") is { Success: true } m ? Number(m.Groups[1].Value) : 0;

    static double Number(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;

    void Publish(Server s, Action change) => _ui.TryEnqueue(() =>
    {
        if (s.Stop.IsCancellationRequested) return;
        change();
        s.Version++;
        Changed?.Invoke();
    });
}
