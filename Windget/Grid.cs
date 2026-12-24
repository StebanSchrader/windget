using System.Runtime.InteropServices;

namespace Windget;

/// <summary>Position d'un widget, en cases de la grille d'un écran.</summary>
public record struct Slot(string Screen, int Col, int Row, int W, int H)
{
    public readonly bool Overlaps(Slot o) => Screen == o.Screen
        && Col < o.Col + o.W && o.Col < Col + W && Row < o.Row + o.H && o.Row < Row + H;
}

/// <summary>Un écran et sa grille, qui est celle des icônes du bureau. Tout est en pixels physiques.</summary>
public sealed class Screen
{
    /// <summary>
    /// Taille d'une case d'icône, lue sur le bureau de l'utilisateur
    /// (voir IconKeeper.ReadGrid). En attendant cette lecture : l'espacement réglé dans Windows.
    /// </summary>
    public static POINT Pitch = new() { X = Native.GetSystemMetrics(38), Y = Native.GetSystemMetrics(39) };

    const double InsetDip = 5;

    /// <summary>Identifiant stable du moniteur. À défaut, son nom GDI.</summary>
    public required string Name { get; init; }
    /// <summary>Nom GDI (\\.\DISPLAY2), que Windows peut renuméroter à chaque branchement.</summary>
    public required string Device { get; init; }
    public required RECT Bounds { get; init; }
    public required RECT Work { get; init; }
    public required double Scale { get; init; }
    public required bool Primary { get; init; }

    /// <summary>Espace laissé autour d'un widget, pris sur ses cases.</summary>
    int Inset => (int)Math.Round(InsetDip * Scale);
    public int Cols => Math.Max(1, (Work.Width + Inset) / Pitch.X);
    public int Rows => Math.Max(1, (Work.Height + Inset) / Pitch.Y);

    public int Width(int cells) => cells * Pitch.X - 2 * Inset;
    public int Height(int cells) => cells * Pitch.Y - 2 * Inset;
    public int CellsX(int pixels) => (int)Math.Round((pixels + 2.0 * Inset) / Pitch.X);
    public int CellsY(int pixels) => (int)Math.Round((pixels + 2.0 * Inset) / Pitch.Y);

    public POINT CellOrigin(int col, int row) => new() { X = Work.Left + col * Pitch.X, Y = Work.Top + row * Pitch.Y };

    public RECT ToRect(Slot s)
    {
        var o = CellOrigin(s.Col, s.Row);
        return new RECT(o.X + Inset, o.Y + Inset, Width(s.W), Height(s.H));
    }

    public int ColAt(int x) => (int)Math.Round((double)(x - Inset - Work.Left) / Pitch.X);
    public int RowAt(int y) => (int)Math.Round((double)(y - Inset - Work.Top) / Pitch.Y);

    /// <summary>Case libre la plus proche de celle demandée.</summary>
    public Slot Nearest(Slot want, IReadOnlyList<Slot> taken)
    {
        want = want with { Screen = Name, W = Math.Min(want.W, Cols), H = Math.Min(want.H, Rows) };
        int maxCol = Cols - want.W, maxRow = Rows - want.H;
        want = want with { Col = Math.Clamp(want.Col, 0, maxCol), Row = Math.Clamp(want.Row, 0, maxRow) };
        Slot best = want; var bestDistance = int.MaxValue;
        for (var c = 0; c <= maxCol; c++)
            for (var r = 0; r <= maxRow; r++)
            {
                var s = want with { Col = c, Row = r };
                var d = (c - want.Col) * (c - want.Col) + (r - want.Row) * (r - want.Row);
                if (d < bestDistance && !taken.Any(s.Overlaps)) { best = s; bestDistance = d; }
            }
        return best;
    }

    /// <summary>Retrouve un écran, même enregistré sous son nom GDI par une ancienne version.</summary>
    public static Screen? Find(IReadOnlyList<Screen> screens, string name) =>
        screens.FirstOrDefault(s => s.Name == name) ?? screens.FirstOrDefault(s => s.Device == name);

    /// <summary>
    /// Place tous les widgets d'un coup, dans l'ordre reçu. Ceux qui tiennent à leur place exacte passent
    /// d'abord : ni un widget décalé, ni celui d'un écran débranché ne peut la leur prendre.
    /// Sur un écran plein, les derniers se chevauchent.
    /// </summary>
    public static List<Slot> PlaceAll(IReadOnlyList<Slot> wanted, IReadOnlyList<Screen> screens)
    {
        var result = wanted.ToList();
        if (screens.Count == 0) return result;
        var primary = screens.FirstOrDefault(s => s.Primary) ?? screens[0];
        var taken = new List<Slot>();

        void Place(List<int> group, Func<int, Screen> screenOf)
        {
            var shifted = new List<int>();
            foreach (var i in group)
            {
                var s = screenOf(i);
                var exact = wanted[i] with { Screen = s.Name };
                if (s.Fits(exact) && !taken.Any(exact.Overlaps)) taken.Add(result[i] = exact); else shifted.Add(i);
            }
            foreach (var i in shifted) taken.Add(result[i] = screenOf(i).Nearest(wanted[i], taken));
        }

        var own = wanted.Select(w => Find(screens, w.Screen)).ToList();
        var all = Enumerable.Range(0, wanted.Count).ToList();
        Place(all.Where(i => own[i] != null).ToList(), i => own[i]!);
        Place(all.Where(i => own[i] == null).ToList(), _ => primary);
        return result;
    }

    bool Fits(Slot s) => s.W > 0 && s.H > 0 && s.Col >= 0 && s.Row >= 0 && s.Col + s.W <= Cols && s.Row + s.H <= Rows;

    public static List<Screen> All()
    {
        var found = new List<(Native.MONITORINFOEX Info, double Scale, string Id)>();
        Native.EnumDisplayMonitors(0, 0, (m, _, _, _) =>
        {
            var i = new Native.MONITORINFOEX { cbSize = Marshal.SizeOf<Native.MONITORINFOEX>() };
            if (Native.GetMonitorInfoW(m, ref i) && Native.GetDpiForMonitor(m, 0, out var dpi, out _) == 0)
                found.Add((i, dpi / 96.0, StableId(i.Device)));
            return true;
        }, 0);
        return found.Select(f => new Screen
        {
            Name = f.Id != "" && found.Count(o => o.Id == f.Id) == 1 ? f.Id : f.Info.Device,
            Device = f.Info.Device, Bounds = f.Info.Monitor, Work = f.Info.Work, Scale = f.Scale, Primary = (f.Info.Flags & 1) != 0,
        }).ToList();
    }

    /// <summary>Chemin d'interface du moniteur branché sur cette sortie, ou "" si Windows ne le donne pas.</summary>
    static string StableId(string device)
    {
        const uint EDD_GET_DEVICE_INTERFACE_NAME = 1, DISPLAY_DEVICE_ACTIVE = 1;
        var d = new DISPLAY_DEVICE { cb = Marshal.SizeOf<DISPLAY_DEVICE>() };
        for (uint n = 0; EnumDisplayDevicesW(device, n, ref d, EDD_GET_DEVICE_INTERFACE_NAME); n++)
            if ((d.StateFlags & DISPLAY_DEVICE_ACTIVE) != 0) return d.DeviceID;
        return "";
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DISPLAY_DEVICE
    {
        public int cb;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string DeviceName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceString;
        public uint StateFlags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceID;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string DeviceKey;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplayDevicesW(string? device, uint n, ref DISPLAY_DEVICE d, uint flags);

    public static Screen At(int x, int y)
    {
        long Distance(RECT r)
        {
            long dx = Math.Max(0, Math.Max(r.Left - x, x - r.Right + 1)), dy = Math.Max(0, Math.Max(r.Top - y, y - r.Bottom + 1));
            return dx * dx + dy * dy;
        }
        return All().MinBy(s => Distance(s.Bounds))!;
    }
}
