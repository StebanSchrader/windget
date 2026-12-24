using System.Runtime.InteropServices;

namespace Windget;

/// <summary>Accès aux icônes du bureau par les interfaces publiques de l'Explorateur.</summary>
public static class DesktopIcons
{
    public const uint AutoArrange = 0x1, SnapToGrid = 0x4;
    const uint PositionItem = 0x80; // SVSI_POSITIONITEM

    public sealed class View : IDisposable
    {
        internal IFolderView2 Folder = null!;
        internal readonly List<nint> Ids = [];
        /// <summary>Positions en coordonnées d'écran.</summary>
        public readonly List<POINT> Positions = [];
        public POINT Spacing;
        public POINT Origin;
        public uint Flags;
        public int IconSize;

        public void Move(IReadOnlyList<(int Index, POINT To)> moves)
        {
            if (moves.Count == 0) return;
            var ids = moves.Select(m => Ids[m.Index]).ToArray();
            var to = moves.Select(m => new POINT { X = m.To.X - Origin.X, Y = m.To.Y - Origin.Y }).ToArray();
            Marshal.ThrowExceptionForHR(Folder.SelectAndPositionItems((uint)ids.Length, ids, to, PositionItem));
        }

        /// <summary>
        /// Étape d'animation. Move ne redessine le bureau qu'après coup ; ce message le fait tout de suite,
        /// à condition que l'alignement sur la grille soit coupé (sinon l'icône est dessinée collée à une case).
        /// </summary>
        public bool Slide(int index, POINT to)
        {
            const uint LVM_SETITEMPOSITION = 0x100F, SMTO_ABORTIFHUNG = 2;
            int x = to.X - Origin.X, y = to.Y - Origin.Y;
            return SendMessageTimeoutW(FindList(), LVM_SETITEMPOSITION, index, (nint)(int)((uint)(ushort)y << 16 | (ushort)x), SMTO_ABORTIFHUNG, 100, out _) != 0;
        }

        public void Dispose() { foreach (var id in Ids) Marshal.FreeCoTaskMem(id); Ids.Clear(); }
    }

    /// <summary>Renvoie null si l'Explorateur n'est pas disponible.</summary>
    public static View? Open()
    {
        try
        {
            var windows = (IShellWindows)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!)!;
            object loc = 0, root = Type.Missing;
            var provider = (IServiceProvider)windows.FindWindowSW(ref loc, ref root, 8, out _, 1);
            Guid sid = new("4C96BE40-915C-11CF-99D3-00AA004AE837"), iid = typeof(IShellBrowser).GUID;
            Marshal.ThrowExceptionForHR(provider.QueryService(ref sid, ref iid, out var browser));
            Marshal.ThrowExceptionForHR(((IShellBrowser)browser).QueryActiveShellView(out var shellView));
            var view = new View { Folder = (IFolderView2)shellView };
            view.Folder.GetSpacing(ref view.Spacing);
            view.Folder.GetCurrentFolderFlags(out view.Flags);
            view.Folder.GetViewModeAndIconSize(out _, out view.IconSize);
            ClientToScreen(FindList(), ref view.Origin);
            Marshal.ThrowExceptionForHR(view.Folder.ItemCount(2, out var count));
            for (var i = 0; i < count; i++)
            {
                if (view.Folder.Item(i, out var id) != 0) continue;
                view.Folder.GetItemPosition(id, out var p);
                view.Ids.Add(id);
                view.Positions.Add(new POINT { X = p.X + view.Origin.X, Y = p.Y + view.Origin.Y });
            }
            return view;
        }
        catch (Exception e) when (e is COMException or InvalidCastException or NullReferenceException) { return null; }
    }

    static nint _list;
    static nint FindList() => IsWindow(_list) ? _list : _list = FindWindowExW(FindDefView(), 0, "SysListView32", null);

    /// <summary>Taille d'une case. Un simple message, assez léger pour être envoyé plusieurs fois par seconde.</summary>
    public static POINT ReadSpacing()
    {
        const uint LVM_GETITEMSPACING = 0x1033, SMTO_ABORTIFHUNG = 2;
        if (SendMessageTimeoutW(FindList(), LVM_GETITEMSPACING, 0, 0, SMTO_ABORTIFHUNG, 50, out var r) == 0) return default;
        return new POINT { X = (int)(r & 0xFFFF), Y = (int)(r >> 16 & 0xFFFF) };
    }

    /// <summary>Fenêtre qui porte les icônes : Progman ou, sur Windows 10 après la vue des tâches ou un diaporama, un WorkerW passé devant lui.</summary>
    public static nint Host()
    {
        const uint GA_ROOT = 2;
        var host = GetAncestor(FindList(), GA_ROOT);
        return host != 0 ? host : FindWindowExW(0, 0, "Progman", null);
    }

    static nint FindDefView()
    {
        var found = FindWindowExW(FindWindowExW(0, 0, "Progman", null), 0, "SHELLDLL_DefView", null);
        // Selon la version de Windows, les icônes sont parfois dans un WorkerW.
        for (nint w = 0; found == 0 && (w = FindWindowExW(0, w, "WorkerW", null)) != 0;)
            found = FindWindowExW(w, 0, "SHELLDLL_DefView", null);
        return found;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern nint FindWindowExW(nint parent, nint after, string? cls, string? title);
    [DllImport("user32.dll")] static extern bool IsWindow(nint h);
    [DllImport("user32.dll")] static extern nint GetAncestor(nint h, uint flags);
    [DllImport("user32.dll")] static extern nint SendMessageTimeoutW(nint h, uint m, nint w, nint l, uint flags, uint ms, out nint result);
    [DllImport("user32.dll")] static extern bool ClientToScreen(nint h, ref POINT p);

    [ComImport, Guid("85CB6900-4D95-11CF-960C-0080C7F4EE85"), InterfaceType(ComInterfaceType.InterfaceIsDual)]
    interface IShellWindows
    {
        void _Count(); void _Item(); void _NewEnum(); void _Register(); void _RegisterPending(); void _Revoke(); void _OnNavigate(); void _OnActivated();
        [return: MarshalAs(UnmanagedType.IDispatch)]
        object FindWindowSW([In] ref object loc, [In] ref object root, int cls, out int hwnd, int options);
    }

    [ComImport, Guid("6D5140C1-7436-11CE-8034-00AA006009FA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IServiceProvider
    {
        [PreserveSig] int QueryService(ref Guid sid, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
    }

    [ComImport, Guid("000214E2-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellBrowser
    {
        void _GetWindow(); void _Help(); void _InsertMenus(); void _SetMenu(); void _RemoveMenus(); void _SetStatus(); void _EnableModeless();
        void _Translate(); void _Browse(); void _GetStream(); void _GetControl(); void _SendControl();
        [PreserveSig] int QueryActiveShellView([MarshalAs(UnmanagedType.IUnknown)] out object view);
    }

    [ComImport, Guid("1AF3A467-214F-4298-908E-06B03E0B39F9"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFolderView2
    {
        void _GetViewMode(); void _SetViewMode(); void _GetFolder();
        [PreserveSig] int Item(int index, out nint id);
        [PreserveSig] int ItemCount(uint flags, out int count);
        void _Items(); void _GetMarked(); void _GetFocused();
        [PreserveSig] int GetItemPosition(nint id, out POINT p);
        [PreserveSig] int GetSpacing(ref POINT p);
        void _GetDefaultSpacing(); void _GetAutoArrange(); void _SelectItem();
        [PreserveSig] int SelectAndPositionItems(uint count, [In, MarshalAs(UnmanagedType.LPArray)] nint[] ids, [In, MarshalAs(UnmanagedType.LPArray)] POINT[] points, uint flags);
        void _SetGroupBy(); void _GetGroupBy(); void _SetViewProperty(); void _GetViewProperty(); void _SetTile(); void _SetExtTile(); void _SetText();
        [PreserveSig] int SetCurrentFolderFlags(uint mask, uint flags);
        [PreserveSig] int GetCurrentFolderFlags(out uint flags);
        void _GetSortCount(); void _SetSort(); void _GetSort(); void _GetItem(); void _GetVisible(); void _GetSelected(); void _GetSelection(); void _GetSelState(); void _InvokeVerb();
        [PreserveSig] int SetViewModeAndIconSize(int mode, int size);
        [PreserveSig] int GetViewModeAndIconSize(out int mode, out int size);
    }
}
