using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth.Advertisement;

namespace Windget.Kit;

/// <summary>
/// Batterie des AirPods. Windows ne la connaît pas, mais ils l'annoncent autour d'eux, par pas de 10 %.
/// On écoute quelques secondes de temps en temps, et seulement tant que des AirPods sont connectés.
/// </summary>
static class AirPodsBattery
{
    const ushort Apple = 0x004C;
    /// <summary>En dessous, le signal vient d'une autre pièce : sans doute les AirPods de quelqu'un d'autre.</summary>
    const int Near = -70;
    static readonly TimeSpan Listen = TimeSpan.FromSeconds(10), Again = TimeSpan.FromMinutes(2), Retry = TimeSpan.FromMinutes(1), Forget = TimeSpan.FromMinutes(15);

    static readonly object _lock = new();
    static BluetoothLEAdvertisementWatcher? _watcher;
    static int _model, _level = -1;
    static DateTime _heardAt, _stopAt, _nextAt;

    /// <summary>Niveau de l'écouteur le moins chargé, ou -1 tant qu'on ne l'a pas entendu. À appeler régulièrement.</summary>
    public static int Read(int model)
    {
        var now = DateTime.UtcNow;
        lock (_lock)
        {
            if (model != _model) { _model = model; _level = -1; _nextAt = default; }
            if (_level >= 0 && now - _heardAt > Forget) _level = -1;
        }
        if (_watcher != null)
        {
            if (now < _stopAt && _heardAt < _stopAt - Listen) return _level;
            Stop();
            _nextAt = now + (_heardAt >= _stopAt - Listen ? Again : Retry);
        }
        else if (now >= _nextAt) Start(now);
        return _level;
    }

    /// <summary>Plus d'AirPods connectés : on n'écoute plus.</summary>
    public static void Reset()
    {
        Stop();
        lock (_lock) { _model = 0; _level = -1; }
    }

    static void Start(DateTime now)
    {
        _stopAt = now + Listen;
        try
        {
            _watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Passive };
            _watcher.AdvertisementFilter.Advertisement.ManufacturerData.Add(new BluetoothLEManufacturerData { CompanyId = Apple });
            _watcher.Received += OnReceived;
            _watcher.Start();
            // Même si le widget disparaît entre-temps, l'écoute ne dure pas.
            var watcher = _watcher;
            _ = Task.Delay(Listen).ContinueWith(_ => { try { watcher.Stop(); } catch (Exception) { } });
        }
        catch (Exception) { _watcher = null; _nextAt = now + Again; } // Bluetooth éteint ou sans basse consommation.
    }

    static void Stop()
    {
        if (_watcher == null) return;
        _watcher.Received -= OnReceived;
        try { _watcher.Stop(); } catch (Exception) { }
        _watcher = null;
    }

    static void OnReceived(BluetoothLEAdvertisementWatcher sender, BluetoothLEAdvertisementReceivedEventArgs e)
    {
        if (e.RawSignalStrengthInDBm < Near) return;
        foreach (var data in e.Advertisement.ManufacturerData)
        {
            // 07 19 01, modèle sur deux octets, état, puis un écouteur par moitié d'octet, de 0 à 10. 15 : inconnu.
            if (data.CompanyId != Apple || data.Data.ToArray() is not [0x07, 0x19, 0x01, var low, var high, _, var pods, ..]) continue;
            int a = pods >> 4, b = pods & 15;
            var level = Math.Min(a <= 10 ? a : 99, b <= 10 ? b : 99);
            if (level == 99) continue;
            lock (_lock)
            {
                if ((high << 8 | low) != _model) continue;
                _level = level * 10; _heardAt = DateTime.UtcNow;
            }
        }
    }
}
