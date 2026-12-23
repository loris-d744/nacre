using System.Collections.Concurrent;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;

namespace Nacre.Services;

/// <summary>
/// Les archives zip, montrées comme un dossier qu'on lit sans pouvoir le changer : « C:\x\photos.zip\été » est le dossier
/// « été » de l'archive. Rien n'est jamais écrit dans l'archive. Un fichier ouvert ou copié est d'abord sorti dans un dossier
/// temporaire (nettoyé au bout d'un jour) ; « Tout extraire » crée un dossier neuf à côté du zip, sans rien remplacer.
/// <para>Un zip venu d'Internet garde sa marque sur ce qui en sort : les protections de Windows continuent de s'appliquer.</para>
/// </summary>
public static class Zips
{
    public const string Ext = ".zip";

    // ------------------------------------------------------------ chemins

    /// <summary>L'archive et l'endroit dedans (« » : sa racine), ou null si ce chemin ne passe pas par une archive.</summary>
    public static (string Zip, string Inside)? Split(string path)
    {
        for (int at = 0; (at = path.IndexOf(Ext, at, StringComparison.OrdinalIgnoreCase)) >= 0;)
        {
            at += Ext.Length;
            if (at < path.Length && path[at] != '\\') continue;
            string zip = path[..at];
            if (File.Exists(zip)) return (zip, path[at..].Trim('\\')); // un vrai dossier peut aussi s'appeler « x.zip »
        }
        return null;
    }

    public static bool Contains(string path) => Split(path) != null;

    /// <summary>
    /// Le chemin d'un élément comme Windows peut l'écrire, ou null s'il cherche à sortir de l'archive (« ..\..\x », « C:\x ») :
    /// il est alors ignoré partout, à la lecture comme à l'extraction.
    /// </summary>
    public static string? SafePath(string name)
    {
        var parts = name.Replace('/', '\\').Split('\\', StringSplitOptions.RemoveEmptyEntries).Where(p => p != ".").ToArray();
        if (parts.Length == 0 || name[0] is '/' or '\\' || parts.Contains("..") || parts[0] is [_, ':', ..]) return null;
        for (int i = 0; i < parts.Length; i++)
        {
            string p = string.Concat(parts[i].Select(c => c < ' ' || "<>:\"|?*".Contains(c) ? '_' : c)).TrimEnd('.', ' ');
            string bare = p.Split('.')[0].ToUpperInvariant();
            if (p.Length == 0 || bare is "CON" or "PRN" or "AUX" or "NUL" || bare.Length == 4 && bare[..3] is "COM" or "LPT" && char.IsDigit(bare[3])) p = "_" + p;
            parts[i] = p;
        }
        return string.Join('\\', parts);
    }

    /// <summary>Les zip s'ouvrent-ils ici ? Non si la personne a choisi une autre appli (7-Zip…) dans Windows.</summary>
    public static bool OpensHere
    {
        get
        {
            var sb = new StringBuilder(260);
            uint n = 260;
            return AssocQueryString(0, 20 /* ASSOCSTR_PROGID */, Ext, null, sb, ref n) != 0 || sb.ToString().Equals("CompressedFolder", StringComparison.OrdinalIgnoreCase);
        }
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)] private static extern int AssocQueryString(int flags, int str, string assoc, string? extra, StringBuilder text, ref uint size);

    // ------------------------------------------------------------ lecture

    /// <summary>Les noms sans indication d'alphabet : en UTF-8 s'ils en sont (Mac, Linux), sinon l'ancien alphabet de Windows.</summary>
    private sealed class NameEncoding : Encoding
    {
        private static readonly Encoding Strict = new UTF8Encoding(false, true);
        private static readonly Encoding Old = CodePagesEncodingProvider.Instance.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage) ?? Latin1;
        private static Encoding For(byte[] b, int i, int n) { try { Strict.GetCharCount(b, i, n); return Strict; } catch (DecoderFallbackException) { return Old; } }
        public override int GetCharCount(byte[] b, int i, int n) => For(b, i, n).GetCharCount(b, i, n);
        public override int GetChars(byte[] b, int i, int n, char[] c, int ci) => For(b, i, n).GetChars(b, i, n, c, ci);
        public override int GetByteCount(char[] c, int i, int n) => UTF8.GetByteCount(c, i, n);
        public override int GetBytes(char[] c, int i, int n, byte[] b, int bi) => UTF8.GetBytes(c, i, n, b, bi);
        public override int GetMaxByteCount(int n) => UTF8.GetMaxByteCount(n);
        public override int GetMaxCharCount(int n) => n + 1;
    }

    private static ZipArchive Open(string zip) =>
        new(new FileStream(zip, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), ZipArchiveMode.Read, false, new NameEncoding());

    private static bool IsFolder(ZipArchiveEntry e) => e.FullName.EndsWith('/') || e.FullName.EndsWith('\\');

    private static IEnumerable<(ZipArchiveEntry e, string path)> All(ZipArchive a)
    {
        foreach (var e in a.Entries) if (e.FullName.Length > 0 && SafePath(e.FullName) is { } p) yield return (e, p);
    }

    /// <summary>Ce que contient un dossier de l'archive, ou null s'il n'y est pas.</summary>
    public static List<FileEntry>? List(string zip, string inside, bool hideExt)
    {
        using var a = Open(zip);
        var found = new Dictionary<string, FileEntry>(StringComparer.OrdinalIgnoreCase);
        bool any = inside.Length == 0;
        foreach (var (e, path) in All(a))
        {
            if (inside.Length > 0 && !path.StartsWith(inside + "\\", StringComparison.OrdinalIgnoreCase)) { any |= path.Equals(inside, StringComparison.OrdinalIgnoreCase) && IsFolder(e); continue; }
            any = true;
            string rest = inside.Length > 0 ? path[(inside.Length + 1)..] : path;
            int cut = rest.IndexOf('\\');
            // Beaucoup d'archives ne notent pas leurs dossiers : on les déduit des fichiers
            bool folder = cut >= 0 || IsFolder(e);
            string name = cut >= 0 ? rest[..cut] : rest;
            if (folder && cut >= 0 && found.ContainsKey(name)) continue;
            found[name] = Entry(zip, inside.Length > 0 ? inside + "\\" + name : name, e, folder, hideExt, null);
        }
        return any ? found.Values.ToList() : null;
    }

    private static FileEntry Entry(string zip, string path, ZipArchiveEntry e, bool folder, bool hideExt, string? detail)
    {
        string name = Path.GetFileName(path);
        var when = e.LastWriteTime.DateTime;
        return new FileEntry
        {
            Path = zip + "\\" + path, Name = name, Label = FileReader.LabelOf(name, folder, hideExt), IsFolder = folder, InZip = true,
            Size = folder ? 0 : e.Length, Modified = when, Created = when, Detail = detail, More = "",
        };
    }

    public static List<FileEntry> Search(string zip, string inside, string[] words, bool hideExt, int max)
    {
        using var a = Open(zip);
        string under = inside.Length > 0 ? inside + "\\" : "";
        return All(a).Where(x => x.path.StartsWith(under, StringComparison.OrdinalIgnoreCase) && FileRules.Matches(Path.GetFileName(x.path), words)).Take(max)
            .Select(x => Entry(zip, x.path, x.e, IsFolder(x.e), hideExt, Path.GetDirectoryName(x.path[under.Length..]) is { Length: > 0 } d ? d : null)).ToList();
    }

    // ------------------------------------------------------------ extraction

    /// <summary>Protégé par un mot de passe : Nacre ne sait pas l'ouvrir.</summary>
    public sealed class LockedException : Exception { }

    /// <summary>
    /// Sort des éléments dans un dossier (« » : tout) et rend ce qui a été créé. Ne remplace jamais un fichier existant.
    /// <paramref name="progress"/> : de 0 à 100, depuis le fil qui travaille.
    /// </summary>
    public static List<string> Extract(string zip, IReadOnlyCollection<string> inside, string to, Action<int>? progress = null)
    {
        using var a = Open(zip);
        var todo = new List<(ZipArchiveEntry e, string to)>();
        var tops = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (e, path) in All(a))
            foreach (string want in inside)
            {
                bool all = want.Length == 0;
                if (!all && !path.Equals(want, StringComparison.OrdinalIgnoreCase) && !path.StartsWith(want + "\\", StringComparison.OrdinalIgnoreCase)) continue;
                int skip = all ? 0 : want.LastIndexOf('\\') + 1;
                string rel = path[skip..];
                todo.Add((e, Path.Combine(to, rel)));
                tops.Add(Path.Combine(to, rel.Split('\\')[0]));
                break;
            }
        if (todo.Any(t => t.e.IsEncrypted)) throw new LockedException();
        long total = todo.Sum(t => t.e.Length), done = 0;
        if (Path.GetPathRoot(Path.GetFullPath(to)) is [_, ':', ..] root && new DriveInfo(root).AvailableFreeSpace < total + 50_000_000) throw new IOException(T("Pas assez de place sur le disque."));
        byte[]? mark = MarkOf(zip);
        var buffer = new byte[128 * 1024];
        int said = -1;
        foreach (var (e, file) in todo)
        {
            if (IsFolder(e)) { Directory.CreateDirectory(file); continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using (var from = e.Open())
            using (var into = new FileStream(file, FileMode.CreateNew, FileAccess.Write))
            {
                long left = e.Length;
                for (int n; (n = from.Read(buffer)) > 0;)
                {
                    if ((left -= n) < 0) throw new InvalidDataException(); // plus gros qu'annoncé : archive piégée ou abîmée
                    into.Write(buffer, 0, n);
                    done += n;
                    int now = total > 0 ? (int)(done * 100 / total) : 100;
                    if (now != said) progress?.Invoke(said = now);
                }
                if (left > 0) throw new InvalidDataException();
            }
            if (mark != null) try { File.WriteAllBytes(file + ":Zone.Identifier", mark); } catch (IOException) { } // disque sans ces marques (clé USB)
            try { File.SetLastWriteTime(file, e.LastWriteTime.DateTime); } catch (ArgumentException) { }
        }
        return tops.ToList();
    }

    /// <summary>« Venu d'Internet » : la marque que Windows pose sur un téléchargement.</summary>
    private static byte[]? MarkOf(string zip) { try { return File.ReadAllBytes(zip + ":Zone.Identifier"); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; } }

    /// <summary>Tout, dans un dossier neuf à côté de l'archive ; il est retiré si l'extraction échoue.</summary>
    public static string ExtractAll(string zip, Action<int>? progress = null)
    {
        string parent = Path.GetDirectoryName(zip)!;
        string to = Path.Combine(parent, FileRules.FreeName(SafePath(Path.GetFileNameWithoutExtension(zip)) ?? "zip", n => Path.Exists(Path.Combine(parent, n))));
        Directory.CreateDirectory(to);
        try { Extract(zip, new[] { "" }, to, progress); }
        catch { try { Directory.Delete(to, true); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { } throw; }
        return to;
    }

    // ------------------------------------------------------------ copies temporaires

    private static readonly string Temp = Path.Combine(Path.GetTempPath(), "Nacre-zip");
    private static readonly ConcurrentDictionary<string, string> _seen = new();

    internal static string FreshFolder() => Directory.CreateDirectory(Path.Combine(Temp, Guid.NewGuid().ToString("N")[..12])).FullName;

    /// <summary>Des éléments d'une même archive, sortis dans un dossier temporaire à part.</summary>
    public static List<string> ToTemp(IReadOnlyCollection<string> paths, Action<int>? progress = null)
    {
        var parts = paths.Select(Split).Where(p => p.HasValue).Select(p => p!.Value).ToList();
        return parts.Count == 0 ? new() : Extract(parts[0].Zip, parts.Select(p => p.Inside).ToList(), FreshFolder(), progress);
    }

    /// <summary>Un seul fichier, à regarder : sorti une seule fois, en lecture seule (le modifier ne changerait pas l'archive).</summary>
    public static string View(FileEntry e)
    {
        string key = $"{e.Path}|{e.Size}|{e.Modified.Ticks}";
        if (_seen.TryGetValue(key, out var known) && File.Exists(known)) return known;
        string file = ToTemp(new[] { e.Path }).First();
        File.SetAttributes(file, FileAttributes.ReadOnly);
        return _seen[key] = file;
    }

    /// <summary>L'élément à montrer dans un aperçu : une copie temporaire s'il vient d'une archive et n'est pas trop gros.</summary>
    public static async Task<FileEntry> ForPreview(FileEntry e)
    {
        if (!e.InZip || e.IsFolder || e.Size > 100_000_000 || !(FileRules.IsText(e.Ext) || FileRules.IsImage(e.Ext) || FileRules.IsMedia(e.Ext) || e.Ext == ".pdf")) return e;
        try
        {
            string file = await Task.Run(() => View(e));
            return new FileEntry { Path = file, Name = e.Name, Label = e.Label, Size = e.Size, Modified = e.Modified, Created = e.Created };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or LockedException or NotSupportedException) { return e; }
    }

    /// <summary>Un fichier vide de ce type : de quoi demander son icône à Windows sans ouvrir l'archive.</summary>
    public static string IconSample(string ext)
    {
        string file = Path.Combine(Temp, "icones", "x" + ext);
        if (!File.Exists(file)) { Directory.CreateDirectory(Path.GetDirectoryName(file)!); File.WriteAllBytes(file, Array.Empty<byte>()); }
        return file;
    }

    /// <summary>Au démarrage : les copies temporaires de plus d'un jour. Celles qu'une appli tient encore restent.</summary>
    public static void CleanSoon() => Task.Run(async () =>
    {
        await Task.Delay(30_000);
        if (!Directory.Exists(Temp)) return;
        foreach (var dir in new DirectoryInfo(Temp).GetDirectories().Where(d => DateTime.Now - d.CreationTime > TimeSpan.FromDays(1)))
            try
            {
                foreach (var f in dir.EnumerateFiles("*", SearchOption.AllDirectories)) if (f.IsReadOnly) f.IsReadOnly = false;
                dir.Delete(true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    });
}
