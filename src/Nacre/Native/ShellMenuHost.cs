using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Nacre.Services;

namespace Nacre.Native;

/// <summary>
/// Le menu clic droit de Windows, lu et lancé dans un petit programme à part (<c>Nacre.exe --menu-windows</c>). Les lignes des
/// autres applis viennent de leurs propres bibliothèques, que Windows charge dans le programme qui montre le menu : si l'une
/// d'elles plante ou se bloque, seul ce petit programme tombe, jamais Nacre.
/// <para>Échanges, une ligne à la fois : il reçoit un <see cref="ShellMenuRequest"/>, rend la liste des
/// <see cref="ShellMenuNode"/>, puis attend « run numéro » (lancer), « show x y » (montrer le menu de Windows) ou la fin.</para>
/// </summary>
internal static class ShellMenuHost
{
    public const string Switch = "--menu-windows";
    private const int First = 1, Last = 0x7FFF;

    private static IntPtr _hwnd, _menu;
    private static IContextMenu? _cm;
    private static IContextMenu2? _cm2;
    private static IContextMenu3? _cm3;
    private static WndProc? _proc; // gardé : Windows l'appelle
    private static readonly ConcurrentQueue<string?> _asked = new();
    private static string _folder = "";
    private static bool _ran;
    private static long _ranAt;

    public static int Run()
    {
        SetErrorMode(0x8003); // une extension qui plante ne montre pas de message
        SetProcessDpiAwarenessContext(new IntPtr(-4)); // vrais pixels de l'écran, comme les endroits que donne Nacre
        OleInitialize(IntPtr.Zero);
        DarkMenus();
        using var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        using var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        try
        {
            if (input.ReadLine() is not { } line || JsonSerializer.Deserialize(line, ShellMenuJson.Default.ShellMenuRequest) is not { } ask) return 1;
            _folder = ask.Folder;
            CreateOwner();
            _cm = Get(ask);
            _cm2 = _cm as IContextMenu2;
            _cm3 = _cm as IContextMenu3;
            _menu = CreatePopupMenu();
            // 0x1000 : les sous-menus sont prêts tout de suite
            int hr = _cm.QueryContextMenu(_menu, 0, First, Last, 0x1000 | (ask.ShowOnly ? 0x100u /* toutes les lignes, comme Maj + clic droit */ : 0));
            if (hr < 0) return 2;
            output.WriteLine(JsonSerializer.Serialize(ask.ShowOnly ? new List<ShellMenuNode>() : Read(_menu, 0, ask.Verbs), ShellMenuJson.Default.ListShellMenuNode));

            new Thread(() =>
            {
                try { while (input.ReadLine() is { } l) { _asked.Enqueue(l); PostMessage(_hwnd, WM_ASKED, IntPtr.Zero, IntPtr.Zero); } } catch { }
                _asked.Enqueue(null); // Nacre a refermé son menu, ou s'est arrêté
                PostMessage(_hwnd, WM_ASKED, IntPtr.Zero, IntPtr.Zero);
            }) { IsBackground = true }.Start();

            while (GetMessage(out var m, IntPtr.Zero, 0, 0) > 0) { TranslateMessage(ref m); DispatchMessage(ref m); }
            OleFlushClipboard(); // « Copier » du menu de Windows : reste collable après notre départ
            return 0;
        }
        catch { return 3; }
    }

    private static void OnAsked()
    {
        while (_asked.TryDequeue(out var l))
        {
            var p = l?.Split(' ');
            if (p is ["run", var id] && int.TryParse(id, out int n)) { GetCursorPos(out var at); Invoke(n, at); }
            else if (p is ["show", var x, var y] && int.TryParse(x, out int px) && int.TryParse(y, out int py)) Show(px, py);
            else if (p == null && !_ran) PostQuitMessage(0);
        }
    }

    /// <summary>Le menu de Windows lui-même, tel quel.</summary>
    private static void Show(int x, int y)
    {
        SetWindowPos(_hwnd, IntPtr.Zero, x, y, 0, 0, 0x15); // les questions d'une extension s'ouvrent sur cet écran
        SetForegroundWindow(_hwnd);
        int id = TrackPopupMenuEx(_menu, 0x0100 /* RETURNCMD */ | 0x0002 /* clic droit accepté */, x, y, _hwnd, IntPtr.Zero);
        PostMessage(_hwnd, 0, IntPtr.Zero, IntPtr.Zero);
        if (id > 0) Invoke(id, new POINT { X = x, Y = y }); else PostQuitMessage(0);
    }

    private static void Invoke(int id, POINT at)
    {
        _ran = true;
        SetWindowPos(_hwnd, IntPtr.Zero, at.X, at.Y, 0, 0, 0x15);
        var info = new CMINVOKECOMMANDINFOEX
        {
            cbSize = Marshal.SizeOf<CMINVOKECOMMANDINFOEX>(), fMask = 0x4000 /* UNICODE */ | 0x20000000 /* PTINVOKE */, hwnd = _hwnd,
            lpVerb = id - First, lpVerbW = id - First, nShow = 1, x = at.X, y = at.Y,
            lpDirectory = _folder.Length > 0 ? _folder : null, lpDirectoryW = _folder.Length > 0 ? _folder : null,
        };
        try { _cm!.InvokeCommand(ref info); } catch { }
        // L'action continue parfois après son retour (fenêtre, copie sur un autre fil) : on reste tant qu'il y a une fenêtre, et 30 s au moins
        _ranAt = Environment.TickCount64;
        SetTimer(_hwnd, 1, 2000, IntPtr.Zero);
    }

    private static void StillNeeded()
    {
        if (Environment.TickCount64 - _ranAt < 30_000) return;
        bool open = false;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out uint pid);
            open |= pid == (uint)Environment.ProcessId && h != _hwnd && IsWindowVisible(h);
            return !open;
        }, IntPtr.Zero);
        if (!open) PostQuitMessage(0);
    }

    // ------------------------------------------------------------ lecture

    private static IContextMenu Get(ShellMenuRequest ask)
    {
        object cm;
        var iid = typeof(IContextMenu).GUID;
        if (ask.Paths.Count == 0)
        {
            ShellFiles.Item(ask.Folder).BindToHandler(IntPtr.Zero, new Guid("3981e226-f559-11d3-8e3a-00c04f6837d5") /* fond du dossier */, iid, out var p);
            cm = Marshal.GetObjectForIUnknown(p);
            Marshal.Release(p);
            return (IContextMenu)cm;
        }
        var ids = new List<IntPtr>();
        try
        {
            foreach (var path in ask.Paths)
                if (SHParseDisplayName(path, IntPtr.Zero, out var id, 0, out _) == 0) ids.Add(id);
            SHCreateShellItemArrayFromIDLists((uint)ids.Count, ids.ToArray(), out var array);
            array.BindToHandler(IntPtr.Zero, new Guid("3981e225-f559-11d3-8e3a-00c04f6837d5") /* éléments choisis */, iid, out var p);
            cm = Marshal.GetObjectForIUnknown(p);
            Marshal.Release(p);
            return (IContextMenu)cm;
        }
        finally { foreach (var id in ids) Marshal.FreeCoTaskMem(id); }
    }

    private static List<ShellMenuNode> Read(IntPtr menu, int depth, bool verbs)
    {
        var l = new List<ShellMenuNode>();
        int n = GetMenuItemCount(menu);
        for (int i = 0; i < n; i++)
        {
            var buffer = Marshal.AllocCoTaskMem(1024);
            try
            {
                Marshal.WriteInt16(buffer, 0);
                var info = new MENUITEMINFO { cbSize = Marshal.SizeOf<MENUITEMINFO>(), fMask = 0x1 | 0x2 | 0x4 | 0x40 | 0x80 | 0x100, dwTypeData = buffer, cch = 511 };
                if (!GetMenuItemInfo(menu, i, true, ref info)) continue;
                if ((info.fType & 0x800) != 0) { l.Add(new ShellMenuNode { Line = true }); continue; }
                var node = new ShellMenuNode { Text = Marshal.PtrToStringUni(buffer) ?? "", Enabled = (info.fState & 0x3) == 0, Checked = (info.fState & 0x8) != 0 };
                if (info.hSubMenu != IntPtr.Zero)
                {
                    if (depth >= 3) continue;
                    Tell(WM_INITMENUPOPUP, info.hSubMenu, new IntPtr(i)); // certaines applis remplissent leur sous-menu à ce moment-là
                    node.Sub = Read(info.hSubMenu, depth + 1, verbs);
                }
                else node.Id = info.wID;
                if (verbs && info.wID is >= First and <= Last) node.Verb = VerbOf(info.wID - First);
                Picture(info.hbmpItem, node);
                l.Add(node);
            }
            finally { Marshal.FreeCoTaskMem(buffer); }
        }
        return l;
    }

    private static string? VerbOf(int id)
    {
        var p = Marshal.AllocCoTaskMem(520);
        try
        {
            Marshal.WriteInt16(p, 0);
            return _cm!.GetCommandString(new IntPtr(id), 4 /* nom interne */, IntPtr.Zero, p, 259) == 0 && Marshal.PtrToStringUni(p) is { Length: > 0 } s ? s : null;
        }
        catch { return null; }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    private static void Picture(IntPtr bmp, ShellMenuNode node)
    {
        if (bmp.ToInt64() is >= -1 and <= 11) return; // pas d'image, ou un dessin que seule l'appli sait faire
        if (GetObject(bmp, Marshal.SizeOf<BITMAP>(), out var b) == 0 || b.Width is <= 0 or > 64 || b.Height is <= 0 or > 64) return;
        var bi = new BITMAPINFOHEADER { biSize = Marshal.SizeOf<BITMAPINFOHEADER>(), biWidth = b.Width, biHeight = -b.Height, biPlanes = 1, biBitCount = 32 };
        var px = new byte[b.Width * b.Height * 4];
        var dc = GetDC(IntPtr.Zero);
        int got = GetDIBits(dc, bmp, 0, (uint)b.Height, px, ref bi, 0);
        ReleaseDC(IntPtr.Zero, dc);
        if (got == 0) return;
        bool alpha = false;
        for (int i = 3; i < px.Length && !alpha; i += 4) alpha = px[i] != 0;
        if (!alpha) for (int i = 3; i < px.Length; i += 4) px[i] = 255;
        (node.W, node.H, node.Pixels) = (b.Width, b.Height, px);
    }

    // ------------------------------------------------------------ fenêtre cachée (messages des sous-menus et des dessins)

    private static void CreateOwner()
    {
        _proc = Proc;
        var c = new WNDCLASS { lpfnWndProc = _proc, lpszClassName = "NacreMenuWindows", hInstance = GetModuleHandle(null) };
        RegisterClass(ref c);
        _hwnd = CreateWindowEx(0x80 /* fenêtre outil */, c.lpszClassName, "Nacre", 0x80000000, 0, 0, 0, 0, IntPtr.Zero, IntPtr.Zero, c.hInstance, IntPtr.Zero);
    }

    private static IntPtr Proc(IntPtr h, uint msg, IntPtr w, IntPtr l)
    {
        switch (msg)
        {
            case WM_ASKED: OnAsked(); return IntPtr.Zero;
            case 0x113 /* WM_TIMER */: StillNeeded(); return IntPtr.Zero;
            case WM_INITMENUPOPUP or 0x2B /* DRAWITEM */ or 0x2C /* MEASUREITEM */ or 0x120 /* MENUCHAR */ when _menu != IntPtr.Zero:
                if (Tell(msg, w, l) is { } r) return r;
                break;
        }
        return DefWindowProc(h, msg, w, l);
    }

    private static IntPtr? Tell(uint msg, IntPtr w, IntPtr l)
    {
        try
        {
            if (_cm3 != null && _cm3.HandleMenuMsg2(msg, w, l, out var r) == 0) return r;
            if (_cm2 != null && msg != 0x120 && _cm2.HandleMenuMsg(msg, w, l) == 0) return IntPtr.Zero;
        }
        catch { }
        return null;
    }

    /// <summary>Le menu de Windows en sombre, comme Nacre. Fonction non documentée : absente, il reste clair.</summary>
    private static void DarkMenus()
    {
        try { SetPreferredAppMode(2); FlushMenuThemes(); } catch { }
    }

    // ------------------------------------------------------------ Windows

    private const uint WM_INITMENUPOPUP = 0x117, WM_ASKED = 0x8001;

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, int first, int last, uint flags);
        [PreserveSig] int InvokeCommand(ref CMINVOKECOMMANDINFOEX info);
        [PreserveSig] int GetCommandString(IntPtr id, uint type, IntPtr reserved, IntPtr name, uint max);
    }
    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2
    {
        void Q(); void I(); void G();
        [PreserveSig] int HandleMenuMsg(uint msg, IntPtr w, IntPtr l);
    }
    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3
    {
        void Q(); void I(); void G(); void H();
        [PreserveSig] int HandleMenuMsg2(uint msg, IntPtr w, IntPtr l, out IntPtr result);
    }
    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
    }

    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct CMINVOKECOMMANDINFOEX
    {
        public int cbSize; public uint fMask; public IntPtr hwnd; public IntPtr lpVerb;
        [MarshalAs(UnmanagedType.LPStr)] public string? lpParameters, lpDirectory;
        public int nShow; public uint dwHotKey; public IntPtr hIcon;
        [MarshalAs(UnmanagedType.LPStr)] public string? lpTitle;
        public IntPtr lpVerbW;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpParametersW, lpDirectoryW, lpTitleW;
        public int x, y;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct MENUITEMINFO
    {
        public int cbSize; public uint fMask, fType, fState; public int wID;
        public IntPtr hSubMenu, hbmpChecked, hbmpUnchecked, dwItemData, dwTypeData; public uint cch; public IntPtr hbmpItem;
    }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAP { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public IntPtr Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BITMAPINFOHEADER { public int biSize, biWidth, biHeight; public ushort biPlanes, biBitCount; public uint biCompression, biSizeImage; public int biX, biY; public uint biUsed, biImportant; public uint pad; }
    [StructLayout(LayoutKind.Sequential)] private struct MSG { public IntPtr hwnd; public uint message; public IntPtr w, l; public uint time; public POINT pt; }
    private delegate IntPtr WndProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    private delegate bool EnumProc(IntPtr h, IntPtr l);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WNDCLASS { public uint style; public WndProc lpfnWndProc; public int a, b; public IntPtr hInstance, hIcon, hCursor, hbr; public string? lpszMenuName; public string lpszClassName; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint attrs, out uint outAttrs);
    [DllImport("shell32.dll", PreserveSig = false)] private static extern void SHCreateShellItemArrayFromIDLists(uint n, IntPtr[] ids, [MarshalAs(UnmanagedType.Interface)] out IShellItemArray array);
    [DllImport("ole32.dll")] private static extern int OleInitialize(IntPtr r);
    [DllImport("user32.dll")] private static extern bool SetProcessDpiAwarenessContext(IntPtr c);
    [DllImport("ole32.dll")] private static extern int OleFlushClipboard();
    [DllImport("kernel32.dll")] private static extern uint SetErrorMode(uint mode);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string? name);
    [DllImport("uxtheme.dll", EntryPoint = "#135")] private static extern int SetPreferredAppMode(int mode);
    [DllImport("uxtheme.dll", EntryPoint = "#136")] private static extern void FlushMenuThemes();
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(IntPtr h, int size, out BITMAP b);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(IntPtr dc, IntPtr bmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bi, uint usage);
    [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr h);
    [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr h, IntPtr dc);
    [DllImport("user32.dll")] private static extern IntPtr CreatePopupMenu();
    [DllImport("user32.dll")] private static extern int GetMenuItemCount(IntPtr menu);
    [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW")] private static extern bool GetMenuItemInfo(IntPtr menu, int item, bool byPosition, ref MENUITEMINFO info);
    [DllImport("user32.dll")] private static extern int TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr hwnd, IntPtr p);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "RegisterClassW")] private static extern ushort RegisterClass(ref WNDCLASS c);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "CreateWindowExW")] private static extern IntPtr CreateWindowEx(uint ex, string cls, string name, uint style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr p);
    [DllImport("user32.dll", EntryPoint = "DefWindowProcW")] private static extern IntPtr DefWindowProc(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll", EntryPoint = "GetMessageW")] private static extern int GetMessage(out MSG m, IntPtr h, uint min, uint max);
    [DllImport("user32.dll")] private static extern bool TranslateMessage(ref MSG m);
    [DllImport("user32.dll", EntryPoint = "DispatchMessageW")] private static extern IntPtr DispatchMessage(ref MSG m);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern void PostQuitMessage(int code);
    [DllImport("user32.dll")] private static extern IntPtr SetTimer(IntPtr h, nint id, uint ms, IntPtr proc);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int cy, uint flags);
    [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc p, IntPtr l);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
