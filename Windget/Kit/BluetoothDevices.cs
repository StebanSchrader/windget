using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Windget.Kit;

/// <param name="Level">-1 : connecté, mais sa batterie est inconnue.</param>
/// <param name="Approximate">L'appareil ne donne que quelques paliers.</param>
sealed record BluetoothDevice(string Name, int Level, bool Approximate);

/// <summary>
/// Appareils Bluetooth connectés et leur batterie, lus directement auprès du gestionnaire de périphériques :
/// quelques millisecondes, donc assez léger pour suivre en direct.
/// </summary>
static unsafe partial class BluetoothDevices
{
    const uint OfEnumerator = 1, Present = 0x100;
    static readonly string[] Enumerators = ["BTHENUM", "BTHLE", "BTHLEDEVICE", "BTHHFENUM"];
    static readonly PropertyKey
        Battery = new() { Format = new("104EA319-6EE2-4701-BD47-8DDBF425BBE5"), Id = 2 },
        Connected = new() { Format = new("83DA6326-97A6-4088-9453-A1923F573B29"), Id = 15 },
        DisplayName = new() { Format = new("B725F130-47EF-101A-A5F1-02608C9EEBAC"), Id = 10 };

    public static List<BluetoothDevice> Read()
    {
        var connected = new Dictionary<string, string>(); // Adresse et nom.
        var levels = new List<(string Id, int Level)>();
        var ids = Enumerators.SelectMany(Ids).ToList();
        foreach (var id in ids)
        {
            if (CM_Locate_DevNodeW(out var node, id, 0) != 0) continue;
            if (Property(node, Battery) is [var level, ..] && level <= 100) levels.Add((id, level));
            if (AddressOf(id) is { } address && Property(node, Connected) is [not 0, ..] && Property(node, DisplayName) is { } name)
                connected[address] = Encoding.Unicode.GetString(name).TrimEnd('\0');
        }
        var devices = new List<BluetoothDevice>();
        var models = new Dictionary<string, (int Vendor, int Product)>();
        foreach (var (address, name) in connected)
        {
            // La batterie et le modèle sont parfois portés par un service de l'appareil, dont l'identifiant contient la même adresse.
            var level = levels.Where(l => l.Id.Contains(address, StringComparison.OrdinalIgnoreCase)).Select(l => l.Level).DefaultIfEmpty(-1).First();
            if (level < 0 && ids.Where(id => id.Contains(address, StringComparison.OrdinalIgnoreCase)).Select(id => Model().Match(id)).FirstOrDefault(m => m.Success) is { } model)
                models[name] = (Convert.ToInt32(model.Groups[1].Value, 16), Convert.ToInt32(model.Groups[2].Value, 16));
            devices.Add(new(name, level, false));
        }
        devices = devices.GroupBy(d => d.Name).Select(g => g.MaxBy(d => d.Level)!).OrderBy(d => d.Name, StringComparer.CurrentCulture).ToList();
        AskDevices(devices, models);
        return devices;
    }

    /// <summary>Appareils dont Windows ne donne pas la batterie, mais qu'on sait interroger autrement.</summary>
    static void AskDevices(List<BluetoothDevice> devices, Dictionary<string, (int Vendor, int Product)> models)
    {
        (int Vendor, int Product) ModelOf(BluetoothDevice d) => d.Level < 0 ? models.GetValueOrDefault(d.Name) : default;
        var airPods = devices.FindIndex(d => ModelOf(d) is { Vendor: 0x004C, Product: >= 0x2000 and < 0x2100 });
        if (airPods < 0) AirPodsBattery.Reset();
        else devices[airPods] = devices[airPods] with { Level = AirPodsBattery.Read(ModelOf(devices[airPods]).Product) };

        var xbox = devices.FindIndex(d => ModelOf(d).Vendor == 0x045E);
        if (xbox >= 0 && devices.Count(d => ModelOf(d).Vendor == 0x045E) == 1) devices[xbox] = devices[xbox] with { Level = XboxBattery.Read(), Approximate = true };
    }

    [GeneratedRegex("VID&[0-9a-f]+([0-9a-f]{4})_PID&([0-9a-f]{4})", RegexOptions.IgnoreCase)]
    private static partial Regex Model();

    /// <summary>« BTHENUM\DEV_0123456789AB\… » désigne l'appareil lui-même, les autres sont ses services.</summary>
    static string? AddressOf(string id)
    {
        var start = id.IndexOf(@"\DEV_", StringComparison.OrdinalIgnoreCase) + 5;
        return start > 4 && id.Length >= start + 12 ? id.Substring(start, 12) : null;
    }

    static string[] Ids(string enumerator)
    {
        if (CM_Get_Device_ID_List_SizeW(out var length, enumerator, OfEnumerator | Present) != 0) return [];
        var text = new char[length];
        return CM_Get_Device_ID_ListW(enumerator, text, length, OfEnumerator | Present) != 0 ? [] : new string(text).Split('\0', StringSplitOptions.RemoveEmptyEntries);
    }

    static byte[]? Property(uint node, PropertyKey key)
    {
        var buffer = stackalloc byte[512];
        var size = 512;
        return CM_Get_DevNode_PropertyW(node, ref key, out _, buffer, ref size, 0) == 0 && size > 0 ? new Span<byte>(buffer, size).ToArray() : null;
    }

    [StructLayout(LayoutKind.Sequential)] struct PropertyKey { public Guid Format; public uint Id; }
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_List_SizeW(out int length, string filter, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Get_Device_ID_ListW(string filter, [Out] char[] ids, int length, uint flags);
    [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode)] static extern int CM_Locate_DevNodeW(out uint node, string id, uint flags);
    [DllImport("cfgmgr32.dll")] static extern int CM_Get_DevNode_PropertyW(uint node, ref PropertyKey key, out uint type, byte* buffer, ref int size, uint flags);
}
