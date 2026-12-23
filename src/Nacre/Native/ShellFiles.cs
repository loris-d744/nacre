using System.Runtime.InteropServices;

namespace Nacre.Native;

/// <summary>Les fonctions de Windows pour les fichiers : opérations (<c>IFileOperation</c>), avis de changement, propriétés.</summary>
internal static class ShellFiles
{
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IShellItem
    {
        void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem ppsi);
        [PreserveSig] int GetDisplayName(uint sigdn, out IntPtr name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem psi, uint hint, out int order);
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperation
    {
        void Advise(IFileOperationProgressSink sink, out uint cookie);
        void Unadvise(uint cookie);
        void SetOperationFlags(uint flags);
        void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        void SetProgressDialog(IntPtr dialog);
        void SetProperties(IntPtr array);
        void SetOwnerWindow(IntPtr owner);
        void ApplyPropertiesToItem(IShellItem item);
        void ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        void RenameItem(IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, IFileOperationProgressSink? sink);
        void RenameItems([MarshalAs(UnmanagedType.IUnknown)] object items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        void MoveItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IFileOperationProgressSink? sink);
        void MoveItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem folder);
        void CopyItem(IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IFileOperationProgressSink? sink);
        void CopyItems([MarshalAs(UnmanagedType.IUnknown)] object items, IShellItem folder);
        void DeleteItem(IShellItem item, IFileOperationProgressSink? sink);
        void DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        void NewItem(IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int hr);
        [PreserveSig] int PreRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostRenameItem(uint flags, IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int hr, IShellItem? created);
        [PreserveSig] int PreMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostMoveItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int hr, IShellItem? created);
        [PreserveSig] int PreCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostCopyItem(uint flags, IShellItem item, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int hr, IShellItem? created);
        [PreserveSig] int PreDeleteItem(uint flags, IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem? created);
        [PreserveSig] int PreNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostNewItem(uint flags, IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int hr, IShellItem? created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }

    public static IFileOperation NewOperation() =>
        (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3ad05575-8857-4850-9277-11b85bdb8e09"))!)!;

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItem item);

    public static IShellItem Item(string path)
    {
        SHCreateItemFromParsingName(path, IntPtr.Zero, typeof(IShellItem).GUID, out var item);
        return item;
    }

    private const uint SIGDN_FILESYSPATH = 0x80058000;

    /// <summary>Le chemin sur le disque (null si ce n'est pas un fichier).</summary>
    public static string? PathOf(IShellItem? item)
    {
        if (item == null || item.GetDisplayName(SIGDN_FILESYSPATH, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    /// <summary>Le nom complet que Windows sait relire, même pour ce qui n'est pas sur le disque (l'intérieur d'un zip, un téléphone).</summary>
    public static string? NameOf(IShellItem? item)
    {
        if (item == null || item.GetDisplayName(0x80028000 /* SIGDN_DESKTOPABSOLUTEPARSING */, out var p) != 0 || p == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUni(p); }
        finally { Marshal.FreeCoTaskMem(p); }
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        void BindToHandler(IntPtr pbc, [MarshalAs(UnmanagedType.LPStruct)] Guid bhid, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        void GetPropertyStore(int flags, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(IntPtr key, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, out IntPtr ppv);
        void GetAttributes(int flags, uint mask, out uint attributes);
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
    }

    [DllImport("shell32.dll")]
    private static extern int SHCreateShellItemArrayFromDataObject(System.Runtime.InteropServices.ComTypes.IDataObject data, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IShellItemArray? items);

    /// <summary>Les éléments de l'Explorateur que contient un glisser ou le presse-papiers (seulement ceux qu'on peut copier).</summary>
    public static List<string> NamesOf(System.Runtime.InteropServices.ComTypes.IDataObject data)
    {
        var names = new List<string>();
        if (SHCreateShellItemArrayFromDataObject(data, typeof(IShellItemArray).GUID, out var items) < 0 || items == null) return names;
        items.GetCount(out uint n);
        for (uint i = 0; i < n; i++)
        {
            items.GetItemAt(i, out var item);
            item.GetAttributes(1 /* SFGAO_CANCOPY */, out uint can);
            if ((can & 1) != 0 && NameOf(item) is { Length: > 0 } name) names.Add(name);
        }
        return names;
    }

    // ------------------------------------------------------------ dossiers connus

    // --- Dimensions et durée, lues par Windows (comme l'Explorateur) ---

    [StructLayout(LayoutKind.Sequential, Pack = 4)] private struct PropKey { public Guid Id; public uint Pid; }
    /// <summary>La place d'un PROPVARIANT : le type, puis la valeur (24 octets en 64 bits).</summary>
    [StructLayout(LayoutKind.Sequential)] private struct PropValue { public ushort Type, R1, R2, R3; public ulong Value; public IntPtr More; }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        [PreserveSig] int GetCount(out uint n);
        [PreserveSig] int GetAt(uint i, out PropKey key);
        [PreserveSig] int GetValue(ref PropKey key, out PropValue value);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHGetPropertyStoreFromParsingName(string path, IntPtr pbc, int flags, [MarshalAs(UnmanagedType.LPStruct)] Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
    [DllImport("ole32.dll")] private static extern int PropVariantClear(ref PropValue v);

    /// <summary>Largeur, hauteur et durée (en 100 ns) d'une image, d'une vidéo ou d'un son ; 0 : Windows ne sait pas.</summary>
    public static (uint w, uint h, ulong ticks) MediaFacts(string path, bool image, bool sound)
    {
        if (SHGetPropertyStoreFromParsingName(path, IntPtr.Zero, 0, typeof(IPropertyStore).GUID, out var store) != 0 || store == null) return default;
        try
        {
            ulong Read(string id, uint pid)
            {
                var key = new PropKey { Id = new Guid(id), Pid = pid };
                if (store.GetValue(ref key, out var v) != 0) return 0;
                ulong n = v.Type switch { 19 /* VT_UI4 */ => (uint)v.Value, 21 /* VT_UI8 */ => v.Value, _ => 0 };
                PropVariantClear(ref v);
                return n;
            }
            const string Img = "6444048F-4C8B-11D1-8B70-080036B11A03", Vid = "64440491-4C8B-11D1-8B70-080036B11A03", Snd = "64440490-4C8B-11D1-8B70-080036B11A03";
            if (image) return ((uint)Read(Img, 3), (uint)Read(Img, 4), 0);
            return sound ? (0, 0, Read(Snd, 3)) : ((uint)Read(Vid, 3), (uint)Read(Vid, 4), Read(Snd, 3));
        }
        finally { Marshal.ReleaseComObject(store); }
    }

    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    public static string? KnownFolder(Guid id)
    {
        int hr = SHGetKnownFolderPath(id, 0, IntPtr.Zero, out var p);
        string? path = hr == 0 ? Marshal.PtrToStringUni(p) : null;
        Marshal.FreeCoTaskMem(p);
        return path;
    }

    // ------------------------------------------------------------ type d'un fichier (« Image PNG »…)

    public static string TypeName(string name, bool folder)
    {
        var info = new NativeMethods.SHFILEINFO();
        NativeMethods.SHGetFileInfo(name, folder ? 0x10u : 0x80u, ref info, (uint)Marshal.SizeOf(info), 0x400 /* TYPENAME */ | 0x10 /* USEFILEATTRIBUTES : le fichier n'est pas ouvert */);
        return info.szTypeName ?? "";
    }

    // ------------------------------------------------------------ avis de changement

    [StructLayout(LayoutKind.Sequential)] private struct SHChangeNotifyEntry { public IntPtr pidl; [MarshalAs(UnmanagedType.Bool)] public bool fRecursive; }
    [DllImport("shell32.dll")] private static extern uint SHChangeNotifyRegister(IntPtr hwnd, int sources, int events, uint msg, int count, ref SHChangeNotifyEntry entry);
    [DllImport("shell32.dll")] private static extern bool SHChangeNotifyDeregister(uint id);
    [DllImport("shell32.dll")] private static extern IntPtr SHChangeNotification_Lock(IntPtr change, uint pid, out IntPtr pidls, out int ev);
    [DllImport("shell32.dll")] private static extern bool SHChangeNotification_Unlock(IntPtr handle);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHParseDisplayName(string name, IntPtr pbc, out IntPtr pidl, uint attrs, out uint outAttrs);

    private const int Disk = 0x0002381F; // création, suppression, changement, renommage (fichiers et dossiers)
    private const int Drives = 0x00000020 | 0x00000040 | 0x00000080 | 0x00000100; // disque ajouté ou retiré, support inséré ou retiré

    /// <summary>
    /// Windows préviendra <paramref name="hwnd"/> quand le contenu du dossier change (ou, avec null, quand un disque arrive ou part).
    /// C'est le mécanisme de l'Explorateur : aucun fichier gardé ouvert, donc une clé USB s'éjecte normalement.
    /// </summary>
    public static uint Watch(IntPtr hwnd, uint msg, string? folder)
    {
        var entry = new SHChangeNotifyEntry { fRecursive = folder == null };
        if (folder != null && SHParseDisplayName(folder, IntPtr.Zero, out entry.pidl, 0, out _) != 0) return 0;
        try { return SHChangeNotifyRegister(hwnd, 0x1 | 0x2 | 0x8000 /* interruptions du disque, actions de l'Explorateur, mémoire partagée */, folder == null ? Drives : Disk, msg, 1, ref entry); }
        finally { if (entry.pidl != IntPtr.Zero) Marshal.FreeCoTaskMem(entry.pidl); }
    }

    public static void Unwatch(uint id) { if (id != 0) SHChangeNotifyDeregister(id); }

    /// <summary>Rend la mémoire de l'avis reçu (Windows la garde sinon).</summary>
    public static void Release(IntPtr wParam, IntPtr lParam)
    {
        var h = SHChangeNotification_Lock(wParam, (uint)lParam.ToInt64(), out _, out _);
        if (h != IntPtr.Zero) SHChangeNotification_Unlock(h);
    }

    // ------------------------------------------------------------ propriétés, « Ouvrir avec »

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHELLEXECUTEINFO
    {
        public int cbSize; public uint fMask; public IntPtr hwnd;
        [MarshalAs(UnmanagedType.LPWStr)] public string lpVerb, lpFile;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpParameters, lpDirectory;
        public int nShow; public IntPtr hInstApp, lpIDList;
        [MarshalAs(UnmanagedType.LPWStr)] public string? lpClass;
        public IntPtr hkeyClass; public uint dwHotKey; public IntPtr hIcon, hProcess;
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "ShellExecuteExW", SetLastError = true)] private static extern bool ShellExecuteEx(ref SHELLEXECUTEINFO info);

    /// <summary>« properties » (fenêtre Propriétés) ou « openas » (Ouvrir avec) sur un fichier.</summary>
    public static bool Verb(IntPtr owner, string path, string verb)
    {
        var info = new SHELLEXECUTEINFO { cbSize = Marshal.SizeOf<SHELLEXECUTEINFO>(), fMask = 0xC /* INVOKEIDLIST */, hwnd = owner, lpVerb = verb, lpFile = path, nShow = 5 };
        return ShellExecuteEx(ref info);
    }

    /// <summary>La cible d'un raccourci (null si elle n'est pas un fichier ou un dossier).</summary>
    public static string? ShortcutTarget(string lnk)
    {
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            try { return shell.CreateShortcut(lnk).TargetPath as string; }
            finally { Marshal.ReleaseComObject(shell); }
        }
        catch { return null; }
    }
}
