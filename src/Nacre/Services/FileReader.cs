using Microsoft.Win32;
using Nacre.Native;

namespace Nacre.Services;

/// <summary>Lit le contenu des dossiers, l'accueil et les favoris. Tout peut être appelé hors du fil de l'interface.</summary>
public static class FileReader
{
    /// <summary>Le contenu lu, ou ce qui l'a empêché (texte déjà traduit).</summary>
    public sealed record Content(List<FileEntry> Items, string? Problem, bool Gone);

    /// <summary>Windows cache-t-il les extensions ? (réglage de l'Explorateur, relu à chaque dossier)</summary>
    private static bool HideExt
    {
        get
        {
            try { using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced"); return k?.GetValue("HideFileExt") is not int v || v != 0; }
            catch { return true; }
        }
    }

    public static string LabelOf(string name, bool folder, bool hideExt)
    {
        if (folder) return name;
        string ext = Path.GetExtension(name).ToLowerInvariant();
        return ext is ".lnk" or ".url" || hideExt && ext.Length > 1 && ext.Length < name.Length ? name[..^ext.Length] : name;
    }

    public static FileEntry Entry(FileSystemInfo i, bool hideExt, string? detail = null)
    {
        bool folder = (i.Attributes & FileAttributes.Directory) != 0;
        DateTime when, born;
        try { (when, born) = (i.LastWriteTime, i.CreationTime); } catch (ArgumentOutOfRangeException) { when = born = default; } // date impossible sur le disque
        return new FileEntry
        {
            Path = i.FullName, Name = i.Name, IsFolder = folder, Size = i is FileInfo f ? f.Length : 0, Modified = when, Created = born, Attributes = i.Attributes,
            Label = LabelOf(i.Name, folder, hideExt), Detail = detail,
        };
    }

    private static readonly EnumerationOptions Flat = new() { IgnoreInaccessible = true, AttributesToSkip = 0 };

    public static Content Read(string path, bool hidden)
    {
        if (path.Length == 0) return new Content(Home(), null, false);
        try
        {
            if (Zips.Split(path) is var (zip, inside))
                return Zips.List(zip, inside, HideExt) is { } packed ? new Content(packed, null, false) : new Content(new(), T("Ce dossier n'existe plus."), true);
            var dir = new DirectoryInfo(path);
            if (!dir.Exists) return new Content(new(), T("Ce dossier n'existe plus."), true);
            bool hideExt = HideExt;
            var list = new List<FileEntry>();
            // La lecture donne aussi taille, date et attributs : aucun fichier n'est ouvert
            foreach (var i in dir.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }))
            {
                bool secret = (i.Attributes & FileAttributes.Hidden) != 0;
                if (secret && (!hidden || (i.Attributes & FileAttributes.System) != 0)) continue; // fichiers protégés de Windows : jamais montrés
                list.Add(Entry(i, hideExt));
            }
            return new Content(list, null, false);
        }
        catch (InvalidDataException) { return new Content(new(), T("Ce zip est abîmé ou incomplet."), false); }
        catch (UnauthorizedAccessException) { return new Content(new(), T("Windows refuse l'accès à ce dossier."), false); }
        catch (Exception ex) when (ex is IOException or ArgumentException or NotSupportedException) { return new Content(new(), T("Impossible de lire ce dossier."), !Exists(path)); }
    }

    /// <summary>Un vrai dossier, ou une archive zip (ou un endroit dedans).</summary>
    public static bool Exists(string path) => Directory.Exists(path) || Zips.Contains(path);

    // ------------------------------------------------------------ recherche dans les sous-dossiers

    public const int MaxFound = 2000;

    /// <summary>Cherche partout sous un dossier ; <paramref name="found"/> reçoit des paquets de résultats, sur ce fil.</summary>
    public static void Search(string root, string query, bool hidden, Action<List<FileEntry>> found, CancellationToken stop)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        bool hideExt = HideExt;
        if (Zips.Split(root) is var (zip, inside)) { found(Zips.Search(zip, inside, words, hideExt, MaxFound)); return; }
        int count = 0;
        var pack = new List<FileEntry>();
        long sent = Environment.TickCount64;
        var todo = new Queue<string>();
        todo.Enqueue(root);
        while (todo.Count > 0 && count < MaxFound && !stop.IsCancellationRequested)
        {
            string dir = todo.Dequeue();
            try
            {
                foreach (var i in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", Flat))
                {
                    if (stop.IsCancellationRequested || count >= MaxFound) break;
                    var a = i.Attributes;
                    if ((a & FileAttributes.Hidden) != 0 && (!hidden || (a & FileAttributes.System) != 0)) continue;
                    // Un lien vers un autre dossier peut tourner en rond : montré, jamais parcouru
                    if ((a & FileAttributes.Directory) != 0 && (a & FileAttributes.ReparsePoint) == 0) todo.Enqueue(i.FullName);
                    if (!FileRules.Matches(i.Name, words)) continue;
                    string rel = Path.GetRelativePath(root, dir);
                    pack.Add(Entry(i, hideExt, rel == "." ? null : rel));
                    count++;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (pack.Count == 0 || Environment.TickCount64 - sent < 250) continue;
            found(pack);
            pack = new();
            sent = Environment.TickCount64;
        }
        if (pack.Count > 0 && !stop.IsCancellationRequested) found(pack);
    }

    // ------------------------------------------------------------ favoris et disques

    private static readonly Dictionary<string, (string id, string name)> Known = new()
    {
        ["known:Desktop"] = ("B4BFCC3A-DB2C-424C-B029-7FE99A87C641", "Bureau"),
        ["known:Downloads"] = ("374DE290-123F-4565-9164-39C4925E467B", "Téléchargements"),
        ["known:Documents"] = ("FDD39AD0-238F-46AF-ADB4-6C85480369C7", "Documents"),
        ["known:Pictures"] = ("33E28130-4E1E-4676-835A-98395C3BC3BB", "Images"),
        ["known:Music"] = ("4BD8D571-6D19-48D3-BE97-422220080E43", "Musique"),
        ["known:Videos"] = ("18989B1D-99B5-455B-841C-AB7C74E4DDFC", "Vidéos"),
    };

    /// <summary>Un favori : ce qui est noté dans les réglages, et où il mène.</summary>
    public sealed record Favorite(string Token, string Path, string Name);

    public static List<Favorite> Favorites(IEnumerable<string>? tokens)
    {
        var list = new List<Favorite>();
        foreach (var t in tokens ?? FilesSettings.DefaultFavorites)
        {
            if (Known.TryGetValue(t, out var k)) { if (ShellFiles.KnownFolder(new Guid(k.id)) is { Length: > 0 } p) list.Add(new Favorite(t, FileRules.Clean(p), T(k.name))); }
            else list.Add(new Favorite(t, t, NameOf(t)));
        }
        return list;
    }

    /// <summary>Le nom d'un dossier pour un onglet ou un titre.</summary>
    public static string NameOf(string path)
    {
        if (path.Length == 0) return T("Accueil");
        string n = Path.GetFileName(path);
        return n.Length > 0 ? n : path.TrimEnd('\\');
    }

    public static List<FileEntry> Drives()
    {
        var list = new List<FileEntry>();
        foreach (var d in DriveInfo.GetDrives())
        {
            string letter = d.Name.TrimEnd('\\'), label = "";
            double? used = null;
            string? detail = null;
            try
            {
                if (!d.IsReady) { if (d.DriveType != DriveType.Network) continue; } // lecteur sans disque
                else
                {
                    label = d.VolumeLabel;
                    if (d.TotalSize > 0) (used, detail) = (1 - (double)d.TotalFreeSpace / d.TotalSize, T("{0} libres sur {1}", FileRules.SizeText(d.TotalFreeSpace), FileRules.SizeText(d.TotalSize)));
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            if (label.Length == 0) label = d.DriveType switch { DriveType.Removable => T("Clé USB"), DriveType.Network => T("Disque réseau"), DriveType.CDRom => T("Lecteur de disque"), _ => T("Disque") };
            list.Add(new FileEntry { Path = d.Name, Name = d.Name, Label = $"{label} ({letter})", IsFolder = true, IsPlace = true, Used = used, Detail = detail });
        }
        return list;
    }

    /// <summary>L'accueil : les favoris, puis les disques.</summary>
    private static List<FileEntry> Home()
    {
        var list = Favorites(Files.Options.Favorites?.ToList()).Where(f => Directory.Exists(f.Path))
            .Select(f => new FileEntry { Path = f.Path, Name = f.Path, Label = f.Name, IsFolder = true, IsPlace = true }).ToList();
        list.AddRange(Drives());
        return list;
    }
}
