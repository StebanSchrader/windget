using System.Runtime.InteropServices;

namespace Windget.Kit;

/// <summary>Batterie du PC, appareils Bluetooth, processeur et mémoire.</summary>
sealed class SystemService
{
    static readonly TimeSpan DevicesEvery = TimeSpan.FromSeconds(1.5);

    static SystemService? _shared;
    public static SystemService Shared => _shared ??= new();

    DateTime _devicesDue, _cpuAt;
    long _idle, _total;

    public double Cpu { get; private set; }
    public double Memory { get; private set; }
    /// <summary>-1 sans batterie.</summary>
    public int Battery { get; private set; } = -1;
    public bool Charging { get; private set; }
    public List<BluetoothDevice> Devices { get; private set; } = [];

    public void Read()
    {
        if (Native.GetSystemPowerStatus(out var p))
        {
            Battery = (p.Flag & 128) != 0 || p.Percent > 100 ? -1 : p.Percent;
            Charging = p.Ac == 1;
        }
        var m = new Native.MEMORY { Size = (uint)Marshal.SizeOf<Native.MEMORY>() };
        if (Native.GlobalMemoryStatusEx(ref m)) Memory = m.Load;
        // Le processeur se mesure entre deux lectures : trop rapprochées, elles ne veulent rien dire.
        if (DateTime.UtcNow - _cpuAt > TimeSpan.FromMilliseconds(900) && Native.GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var total = kernel + user;
            if (_total > 0 && total > _total) Cpu = Math.Clamp(100.0 * (1 - (double)(idle - _idle) / (total - _total)), 0, 100);
            _idle = idle; _total = total; _cpuAt = DateTime.UtcNow;
        }
        if (DateTime.UtcNow < _devicesDue) return;
        _devicesDue = DateTime.UtcNow + DevicesEvery;
        Devices = BluetoothDevices.Read();
    }
}
