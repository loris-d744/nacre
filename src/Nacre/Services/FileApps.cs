using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Media;
using Microsoft.Win32;
using Nacre.Native;

namespace Nacre.Services;

/// <summary>Une appli qui sait ouvrir un fichier.</summary>
/// <param name="Id">Son nom chez Windows (chemin du programme ou identifiant).</param>
public sealed record FileApp(string Id, string Name, ImageSource? Icon);

/// <summary>Un type de fichier vide à créer (« Nouveau »).</summary>
/// <param name="Template">Modèle à copier (nom ou chemin), ou null.</param>
/// <param name="Data">Contenu de départ, ou null.</param>
public sealed record NewFileType(string Ext, string Name, string? Template, byte[]? Data, ImageSource? Icon);

/// <summary>« Ouvrir avec », « Nouveau » et « Partager » : ce que Windows connaît des applis installées.</summary>
public static class FileApps
{
    // ------------------------------------------------------------ ouvrir avec

    [ComImport, Guid("973810ae-9599-4b88-9e4d-6ee98c9552da"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumAssocHandlers { [PreserveSig] int Next(uint n, [MarshalAs(UnmanagedType.Interface)] out IAssocHandler? h, out uint got); }

    [ComImport, Guid("f04061ac-1659-4a3f-a954-775aa57fc083"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAssocHandler
    {
        [PreserveSig] int GetName([MarshalAs(UnmanagedType.LPWStr)] out string? name);
        [PreserveSig] int GetUIName([MarshalAs(UnmanagedType.LPWStr)] out string? name);
        [PreserveSig] int GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] out string? path, out int index);
        [PreserveSig] int IsRecommended();
        [PreserveSig] int MakeDefault([MarshalAs(UnmanagedType.LPWStr)] string description);
        [PreserveSig] int Invoke(IntPtr data);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern int SHAssocEnumHandlers(string ext, int filter, [MarshalAs(UnmanagedType.Interface)] out IEnumAssocHandlers? list);
    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int SHLoadIndirectString(string source, StringBuilder text, int size, IntPtr r);

    /// <summary>Les applis que Windows conseille pour ce fichier, la plus utilisée d'abord.</summary>
    public static Task<List<FileApp>> ForAsync(string path) => OnShellThread(() =>
    {
        var l = new List<FileApp>();
        Each(Path.GetExtension(path), h =>
        {
            if (h.GetName(out var id) != 0 || string.IsNullOrEmpty(id) || h.GetUIName(out var name) != 0 || string.IsNullOrWhiteSpace(name)) return false;
            if (l.Any(a => a.Name.Equals(name, StringComparison.CurrentCultureIgnoreCase))) return false;
            l.Add(new FileApp(id, name, IconOf(h, id)));
            return l.Count >= 10;
        });
        return l;
    });

    public static Task<bool> OpenWithAsync(string path, string appId) => OnShellThread(() =>
    {
        bool done = false;
        Each(Path.GetExtension(path), h =>
        {
            if (h.GetName(out var id) != 0 || id != appId) return false;
            ShellFiles.Item(path).BindToHandler(IntPtr.Zero, new Guid("b8c0bd9f-ed24-455c-83e6-d5390c4fe8c4"), new Guid("0000010e-0000-0000-c000-000000000046") /* IDataObject */, out var data);
            try { done = h.Invoke(data) >= 0; }
            finally { Marshal.Release(data); }
            return true;
        });
        return done;
    });

    private static void Each(string ext, Func<IAssocHandler, bool> stop)
    {
        if (ext.Length < 2 || SHAssocEnumHandlers(ext, 1 /* conseillées */, out var list) != 0 || list == null) return;
        try
        {
            while (list.Next(1, out var h, out uint got) == 0 && got == 1 && h != null)
                try { if (stop(h)) return; } finally { Marshal.ReleaseComObject(h); }
        }
        finally { Marshal.ReleaseComObject(list); }
    }

    private static ImageSource? IconOf(IAssocHandler h, string id)
    {
        try
        {
            if (File.Exists(id)) return ShellIcons.Icon(id, 32);
            if (h.GetIconLocation(out var where, out _) != 0 || string.IsNullOrEmpty(where)) return null;
            if (where[0] == '@')
            {
                // Appli du Store : « @{paquet?ms-resource…} » désigne une image du paquet
                var file = new StringBuilder(1024);
                if (SHLoadIndirectString(where, file, file.Capacity, IntPtr.Zero) != 0) return null;
                where = file.ToString();
            }
            return !File.Exists(where) ? null : where.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? CoverService.LoadFile(where, 32) : ShellIcons.Icon(where, 32);
        }
        catch { return null; }
    }

    /// <summary>Les fonctions de Windows pour les fichiers veulent leur propre genre de fil ; l'interface n'attend pas.</summary>
    private static Task<T> OnShellThread<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>();
        var t = new Thread(() => { try { done.SetResult(work()); } catch (Exception ex) { done.SetException(ex); } }) { IsBackground = true, Name = "Nacre : applis d'un fichier" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task;
    }

    // ------------------------------------------------------------ nouveau

    private static Task<List<NewFileType>>? _types;

    /// <summary>Les fichiers que les applis installées savent créer vides (texte, Word…), d'après la liste que garde Windows.</summary>
    public static Task<List<NewFileType>> NewTypesAsync() => _types ??= OnShellThread(() =>
    {
        var l = new List<NewFileType>();
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Discardable\PostSetup\ShellNew");
        foreach (var ext in MenuMath.NewTypes(key?.GetValue("Classes") as string[] ?? Array.Empty<string>()))
            try { if (ReadType(ext) is { } t) l.Add(t); } catch { } // un type mal déclaré ne cache pas les autres
        return l;
    });

    private static NewFileType? ReadType(string ext)
    {
        using var root = Registry.ClassesRoot.OpenSubKey(ext);
        string? template = null;
        byte[]? data = null;
        bool ok = ext == ".txt"; // toujours là, même si Windows ne le propose pas
        if (root != null)
            foreach (var where in new[] { "ShellNew", (root.GetValue(null) as string ?? "?") + @"\ShellNew" })
            {
                using var k = root.OpenSubKey(where);
                if (k == null) continue;
                if (k.GetValue("NullFile") != null) ok = true;
                if (k.GetValue("Data") is { } d) { data = d as byte[] ?? Encoding.UTF8.GetBytes(d.ToString()!); ok = true; }
                if (k.GetValue("FileName") is string { Length: > 0 } f) { template = f; ok = true; }
                if (ok) break;
            }
        return ok ? new NewFileType(ext, ShellFiles.TypeName("x" + ext, false), template, data, ShellIcons.TypeIcon(ext)) : null;
    }

    // ------------------------------------------------------------ partager

    /// <summary>Ouvre la fenêtre « Partager » de Windows avec ces fichiers.</summary>
    public static void Share(IntPtr hwnd, IReadOnlyList<string> files)
    {
        var manager = Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.GetForWindow(hwnd);
        async void Give(Windows.ApplicationModel.DataTransfer.DataTransferManager m, Windows.ApplicationModel.DataTransfer.DataRequestedEventArgs e)
        {
            m.DataRequested -= Give;
            var later = e.Request.GetDeferral();
            try
            {
                var items = new List<Windows.Storage.IStorageItem>();
                foreach (var f in files) items.Add(await Windows.Storage.StorageFile.GetFileFromPathAsync(f));
                e.Request.Data.Properties.Title = files.Count == 1 ? Path.GetFileName(files[0]) : T("{0} éléments", files.Count);
                e.Request.Data.SetStorageItems(items);
            }
            catch (Exception ex) { App.Log(new InvalidOperationException("Partage : " + ex.GetType().Name)); }
            finally { later.Complete(); }
        }
        manager.DataRequested += Give;
        Windows.ApplicationModel.DataTransfer.DataTransferManagerInterop.ShowShareUIForWindow(hwnd);
    }
}
