using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;

namespace Windget;

/// <summary>Écarte les icônes placées sous un widget, puis les ramène quand la place se libère.</summary>
public sealed class IconKeeper
{
    readonly Dictionary<string, (POINT Home, POINT Now)> _moved = [];

    List<string> _order = [];
    /// <summary>Place de l'image dans sa case.</summary>
    static POINT _inset;

    /// <summary>Relit la taille des cases d'icônes. Renvoie vrai si elle a changé.</summary>
    public static bool ReadGrid()
    {
        var pitch = DesktopIcons.ReadSpacing();
        // Pour essayer d'autres tailles d'icônes sans toucher au bureau : WINDGET_TEST_PITCH=150x170
        if (Environment.GetEnvironmentVariable("WINDGET_TEST_PITCH")?.Split('x') is [var x, var y]) pitch = new POINT { X = int.Parse(x), Y = int.Parse(y) };
        if (pitch.X < 16 || pitch.Y < 16 || Same(pitch, Screen.Pitch)) return false;
        Screen.Pitch = pitch;
        return true;
    }

    /// <summary>Passe des positions des images à celles de leurs cases.</summary>
    static List<POINT> Cells(DesktopIcons.View view)
    {
        // L'image est centrée en largeur ; en hauteur, on retient l'écart commun à la plupart des icônes.
        _inset.X = Math.Max(0, (Screen.Pitch.X - view.IconSize) / 2);
        var y = view.Positions.GroupBy(p => Mod(p.Y, Screen.Pitch.Y)).MaxBy(g => g.Count());
        if (y != null && y.Key < Screen.Pitch.Y / 5 && y.Count() * 2 > view.Positions.Count) _inset.Y = y.Key;
        return view.Positions.Select(p => new POINT { X = p.X - _inset.X, Y = p.Y - _inset.Y }).ToList();
    }

    static readonly string Settings = Path.Combine(AppContext.BaseDirectory, "auto-arrange");

    /// <summary>
    /// Windget range les icônes à la place de Windows, qui ne sait pas contourner un widget.
    /// Retenu sur disque : après un arrêt brutal, le réglage de Windows est encore coupé.
    /// </summary>
    public bool AutoArrange
    {
        get => File.Exists(Settings);
        set { if (value) File.WriteAllText(Settings, ""); else File.Delete(Settings); }
    }

    /// <summary>Rend le rangement à Windows, ou leur place aux icônes écartées.</summary>
    public void Release()
    {
        Arrange([]);
        Finish();
        if (!AutoArrange) return;
        using var view = DesktopIcons.Open();
        view?.Folder.SetCurrentFolderFlags(DesktopIcons.AutoArrange, DesktopIcons.AutoArrange);
    }

    // --- Session : de la première icône à bouger jusqu'à la fin de l'animation ---

    sealed class Session(DesktopIcons.View view, List<string> keys, List<POINT> cells)
    {
        public readonly DesktopIcons.View View = view;
        public readonly List<string> Keys = keys;
        /// <summary>Places au début du geste. Tout est recalculé à partir d'elles, donc rien ne dérive en route.</summary>
        public List<POINT> Start = cells;
        public List<POINT> Target = [.. cells];
        public POINT?[] Homes = new POINT?[keys.Count];
        public List<int> Order = [];
        public readonly double[] X = cells.Select(p => (double)p.X).ToArray(), Y = cells.Select(p => (double)p.Y).ToArray();
        /// <summary>Le widget est encore tenu par la souris.</summary>
        public bool Gesture;
    }

    /// <summary>Vitesse des icônes : plus c'est grand, plus elles glissent lentement.</summary>
    const double SmoothingMs = 80;

    /// <summary>Présent tant que l'alignement sur la grille est coupé : permet de le rétablir après un arrêt brutal.</summary>
    static readonly string SnapMarker = Path.Combine(AppContext.BaseDirectory, "snap-off");

    readonly DispatcherQueueTimer _timer;
    readonly Stopwatch _clock = new();
    Session? _session;

    public IconKeeper()
    {
        _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        _timer.Interval = TimeSpan.FromMilliseconds(10);
        _timer.Tick += (_, _) => Step(1 - Math.Exp(-_clock.Elapsed.TotalMilliseconds / SmoothingMs));
    }

    /// <summary>Des icônes sont en train de bouger : leurs positions à l'écran ne veulent rien dire.</summary>
    public bool Busy => _session != null;

    /// <summary>Écarte les icônes pendant que le widget est déplacé ou agrandi, sans rien décider encore.</summary>
    public void Preview(IReadOnlyList<Slot> widgets)
    {
        if (_session is not { Gesture: true }) Begin(resized: false);
        if (_session == null) return;
        _session.Gesture = true;
        Aim(widgets);
    }

    /// <param name="resized">La taille des cases vient de changer : les positions sont brouillées, on se fie à l'ordre connu.</param>
    public void Arrange(IReadOnlyList<Slot> widgets, bool resized = false)
    {
        if (resized) End();
        if (_session is not { Gesture: true }) Begin(resized);
        if (_session is not { } s) return;
        s.Gesture = false;
        Aim(widgets);
        _order = s.Order.Select(i => s.Keys[i]).ToList();
        _moved.Clear();
        if (AutoArrange) return;
        for (var i = 0; i < s.Keys.Count; i++)
        {
            var home = s.Homes[i] ?? s.Start[i];
            if (!Same(home, s.Target[i])) _moved[s.Keys[i]] = (home, s.Target[i]);
        }
    }

    void Begin(bool resized)
    {
        if (_session is { } running) running.Start = [.. running.Target]; // Animation en cours : on repart de son arrivée.
        else
        {
            var view = DesktopIcons.Open();
            if (view == null) return;
            if ((view.Flags & DesktopIcons.AutoArrange) != 0)
            {
                AutoArrange = true;
                view.Folder.SetCurrentFolderFlags(DesktopIcons.AutoArrange, 0);
            }
            // L'alignement sur la grille empêche de dessiner une icône entre deux cases.
            if ((view.Flags & DesktopIcons.SnapToGrid) != 0) File.WriteAllText(SnapMarker, "");
            if (File.Exists(SnapMarker)) view.Folder.SetCurrentFolderFlags(DesktopIcons.SnapToGrid, 0);
            _session = new Session(view, view.Ids.Select(Key).ToList(), Cells(view));
        }
        var s = _session;
        s.Order = resized && _order.Count > 0
            ? Enumerable.Range(0, s.Keys.Count).OrderBy(i => _order.IndexOf(s.Keys[i]) is var n && n < 0 ? int.MaxValue : n).ToList()
            : ReadingOrder(s.Start);
        for (var i = 0; i < s.Keys.Count; i++)
            // Une icône déplacée à la main perd son ancienne place : la nouvelle devient la bonne.
            s.Homes[i] = !resized && _moved.TryGetValue(s.Keys[i], out var m) && Same(m.Now, s.Start[i]) ? m.Home : null;
    }

    void Aim(IReadOnlyList<Slot> widgets)
    {
        var s = _session!;
        var screens = Screen.All();
        s.Target = [.. s.Start];
        foreach (var (i, to) in AutoArrange ? PlanAuto(s.Start, s.Order, screens, widgets) : Plan(s.Start, s.Homes, screens, widgets)) s.Target[i] = to;
        if (_timer.IsRunning) return;
        _clock.Restart();
        _timer.Start();
    }

    /// <summary>Rapproche les icônes de leur place. Changer de cible en route ne crée pas d'à-coup.</summary>
    void Step(double part)
    {
        _clock.Restart();
        if (_session is not { } s) { _timer.Stop(); return; }
        var moves = new List<(int, POINT)>();
        for (var i = 0; i < s.Target.Count; i++)
        {
            var to = s.Target[i];
            if (s.X[i] == to.X && s.Y[i] == to.Y) continue;
            s.X[i] += (to.X - s.X[i]) * part;
            s.Y[i] += (to.Y - s.Y[i]) * part;
            if (Math.Abs(to.X - s.X[i]) < 1 && Math.Abs(to.Y - s.Y[i]) < 1) { s.X[i] = to.X; s.Y[i] = to.Y; }
            moves.Add((i, new POINT { X = (int)Math.Round(s.X[i]) + _inset.X, Y = (int)Math.Round(s.Y[i]) + _inset.Y }));
        }
        if (moves.Count == 0) { _timer.Stop(); if (!s.Gesture) End(); return; }
        // L'Explorateur ne répond plus, ou a redémarré.
        if (!moves.All(m => s.View.Slide(m.Item1, m.Item2))) End();
    }

    /// <summary>Appelé à chaque mouvement de souris, qui peut sinon retarder le minuteur.</summary>
    public void Tick() { if (_timer.IsRunning && _clock.ElapsedMilliseconds >= 10) Step(1 - Math.Exp(-_clock.Elapsed.TotalMilliseconds / SmoothingMs)); }

    void Finish() { if (_session != null) Step(1); End(); }

    void End()
    {
        _timer.Stop();
        if (_session is not { } s) return;
        _session = null;
        try
        {
            // Places exactes, enregistrées par l'Explorateur, puis retour de l'alignement sur la grille.
            s.View.Move(Enumerable.Range(0, s.Target.Count).Where(i => !Same(s.Target[i], s.Start[i]))
                .Select(i => (i, new POINT { X = s.Target[i].X + _inset.X, Y = s.Target[i].Y + _inset.Y })).ToList());
            if (File.Exists(SnapMarker) && s.View.Folder.SetCurrentFolderFlags(DesktopIcons.SnapToGrid, DesktopIcons.SnapToGrid) >= 0) File.Delete(SnapMarker);
        }
        catch (Exception) { } // L'Explorateur a redémarré, ou une icône a disparu.
        s.View.Dispose();
    }

    /// <summary>
    /// Rangement automatique : les icônes remplissent les colonnes dans leur ordre actuel, en sautant
    /// les cases des widgets. L'ordre étant conservé, elles se resserrent quand le widget s'en va.
    /// </summary>
    public static List<(int Index, POINT To)> PlanAuto(IReadOnlyList<POINT> icons, IReadOnlyList<int> order, IReadOnlyList<Screen> screens, IReadOnlyList<Slot> widgets)
    {
        var moves = new List<(int, POINT)>();
        var overflow = new List<int>();
        var free = screens.ToDictionary(s => s.Name, s => new Queue<POINT>(
            from c in Enumerable.Range(0, s.Cols)
            from r in Enumerable.Range(0, s.Rows)
            where !widgets.Any(w => w.Overlaps(new Slot(s.Name, c, r, 1, 1)))
            select s.CellOrigin(c, r)));
        void Put(int i, POINT to) { if (!Same(icons[i], to)) moves.Add((i, to)); }

        foreach (var i in order)
            if (ScreenOf(icons[i], screens) is { } s && free[s.Name].TryDequeue(out var to)) Put(i, to); else overflow.Add(i);
        foreach (var i in overflow)
            foreach (var s in screens.OrderBy(s => s.Primary ? 0 : 1))
                if (free[s.Name].TryDequeue(out var to)) { Put(i, to); break; }
        return moves;
    }

    /// <summary>Colonne par colonne, de haut en bas.</summary>
    static List<int> ReadingOrder(IReadOnlyList<POINT> icons) => Enumerable.Range(0, icons.Count)
        .OrderBy(i => (int)Math.Round((double)icons[i].X / Screen.Pitch.X)).ThenBy(i => icons[i].Y).ThenBy(i => icons[i].X).ToList();

    /// <summary>Sans rangement automatique : seules les icônes couvertes bougent. Ne modifie rien.</summary>
    public static List<(int Index, POINT To)> Plan(IReadOnlyList<POINT> icons, IReadOnlyList<POINT?> homes, IReadOnlyList<Screen> screens, IReadOnlyList<Slot> widgets)
    {
        bool Covered(POINT p) => ScreenOf(p, screens) is { } s && widgets.Any(w => w.Screen == s.Name && Overlaps(p, s.CellOrigin(w.Col, w.Row), w.W * Screen.Pitch.X, w.H * Screen.Pitch.Y));
        var now = icons.ToList();
        bool Free(POINT p, int self) => !Covered(p) && !now.Where((o, i) => i != self && Overlaps(o, p, Screen.Pitch.X, Screen.Pitch.Y)).Any();

        var moves = new Dictionary<int, POINT>();
        void Move(int i, POINT to) { now[i] = to; moves[i] = to; }

        for (var i = 0; i < now.Count; i++)
            if (homes[i] is { } home && Free(home, i)) Move(i, home);

        for (var i = 0; i < now.Count; i++)
        {
            if (!Covered(now[i])) continue;
            var from = homes[i] ?? now[i];
            var here = ScreenOf(now[i], screens);
            foreach (var s in screens.OrderBy(s => s == here ? 0 : 1))
            {
                var cells = from c in Enumerable.Range(0, s.Cols) from r in Enumerable.Range(0, s.Rows) select s.CellOrigin(c, r);
                var spot = cells.Where(p => Free(p, i)).OrderBy(p => Math.Pow(p.X - from.X, 2) + Math.Pow(p.Y - from.Y, 2)).Cast<POINT?>().FirstOrDefault();
                if (spot is { } to) { Move(i, to); break; }
            }
        }
        return moves.Where(m => !Same(m.Value, icons[m.Key])).Select(m => (m.Key, m.Value)).ToList();
    }

    // Marge d'un quart de case, pour les icônes posées sans alignement.
    static bool Overlaps(POINT icon, POINT area, int w, int h)
    {
        int mx = Screen.Pitch.X / 4, my = Screen.Pitch.Y / 4;
        return icon.X + Screen.Pitch.X - mx > area.X && icon.X + mx < area.X + w && icon.Y + Screen.Pitch.Y - my > area.Y && icon.Y + my < area.Y + h;
    }

    static Screen? ScreenOf(POINT p, IReadOnlyList<Screen> screens) =>
        screens.FirstOrDefault(s => Contains(s.Bounds, new POINT { X = p.X + Screen.Pitch.X / 2, Y = p.Y + Screen.Pitch.Y / 2 }));

    static string Key(nint id)
    {
        var bytes = new byte[(ushort)Marshal.ReadInt16(id)];
        Marshal.Copy(id, bytes, 0, bytes.Length);
        return Convert.ToBase64String(bytes);
    }

    static bool Contains(RECT r, POINT p) => p.X >= r.Left && p.X < r.Right && p.Y >= r.Top && p.Y < r.Bottom;
    static bool Same(POINT a, POINT b) => a.X == b.X && a.Y == b.Y;
    static int Mod(int a, int b) => (a % b + b) % b;
}
