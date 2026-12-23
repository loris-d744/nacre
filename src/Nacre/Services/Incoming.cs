using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows;
using Nacre.Native;
using IDataObject = System.Windows.IDataObject;
using ComData = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Nacre.Services;

/// <summary>
/// Ce qu'une autre appli glisse (ou met dans le presse-papiers). Trois façons de l'annoncer :
/// <list type="bullet">
/// <item>de vrais fichiers du disque (<c>FileDrop</c>) ;</item>
/// <item>des éléments de l'Explorateur qui ne sont pas sur le disque (l'intérieur d'un zip ouvert dans Windows, un téléphone) :
/// Windows sait les copier d'après leur nom complet ;</item>
/// <item>des fichiers « à venir » (pièce jointe d'un mail, image d'un navigateur) : leur contenu se lit au moment du dépôt.</item>
/// </list>
/// </summary>
public sealed class Incoming
{
    private const string Items = "Shell IDList Array", Descriptor = "FileGroupDescriptorW", Contents = "FileContents";

    /// <summary>Les chemins, ou les noms complets que Windows comprend. Vide pour des fichiers « à venir ».</summary>
    public List<string> Paths { get; private init; } = new();
    /// <summary>Les noms des fichiers « à venir » (null : à ignorer).</summary>
    private List<string?> Coming { get; init; } = new();
    /// <summary>Pas sur le disque : on ne peut que copier.</summary>
    public bool Virtual { get; private init; }
    public bool NeedsSaving => Coming.Count > 0;
    public int Count => NeedsSaving ? Coming.Count(n => n != null) : Paths.Count;

    // Pendant un glisser, la même question revient à chaque mouvement de la souris
    private static readonly WeakReference<IDataObject?> _last = new(null);
    private static Incoming _lastAnswer = new();

    public static bool Has(IDataObject? d) => d != null && (d.GetDataPresent(DataFormats.FileDrop) || d.GetDataPresent(Items) || d.GetDataPresent(Descriptor));

    public static Incoming From(IDataObject? data)
    {
        if (data == null) return new();
        if (_last.TryGetTarget(out var same) && ReferenceEquals(same, data)) return _lastAnswer;
        var r = Read(data);
        _lastAnswer = r;
        _last.SetTarget(data);
        return r;
    }

    private static Incoming Read(IDataObject data)
    {
        try
        {
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] f && f.Any(p => p.Length > 0)) return new() { Paths = f.Where(p => p.Length > 0).ToList() };
            if (data.GetDataPresent(Items) && data is ComData com && ShellFiles.NamesOf(com) is { Count: > 0 } names)
                return new() { Paths = names, Virtual = names.Any(n => !Path.Exists(n)) };
            if (data.GetDataPresent(Descriptor) && data.GetDataPresent(Contents) && data.GetData(Descriptor) is MemoryStream s)
            {
                var coming = Names(s.ToArray());
                if (coming.Any(n => n != null)) return new() { Coming = coming, Virtual = true };
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ExternalException or OutOfMemoryException or ArgumentException) { } // l'autre appli a mal répondu : rien à prendre
        return new();
    }

    // ------------------------------------------------------------ fichiers « à venir »

    private const int DescriptorSize = 592, NameAt = 72, AttributesAt = 36;

    /// <summary>Les noms d'un <c>FILEGROUPDESCRIPTORW</c>, sûrs à écrire ; null pour un dossier ou un nom qui cherche à sortir.</summary>
    public static List<string?> Names(byte[] b)
    {
        var names = new List<string?>();
        if (b.Length < 4) return names;
        int n = Math.Min(BitConverter.ToInt32(b, 0), (b.Length - 4) / DescriptorSize);
        for (int i = 0; i < n; i++)
        {
            int at = 4 + i * DescriptorSize;
            string name = Encoding.Unicode.GetString(b, at + NameAt, DescriptorSize - NameAt);
            int end = name.IndexOf('\0');
            if (end >= 0) name = name[..end];
            bool folder = (BitConverter.ToUInt32(b, at) & 4) != 0 && (BitConverter.ToUInt32(b, at + AttributesAt) & 0x10) != 0;
            names.Add(folder || name.Length == 0 ? null : Zips.SafePath(name));
        }
        return names;
    }

    /// <summary>Écrit les fichiers « à venir » dans un dossier temporaire, et rend ce qu'il faut copier à l'arrivée.</summary>
    public List<string> Save(IDataObject data)
    {
        string dir = Zips.FreshFolder();
        var com = (ComData)data;
        for (int i = 0; i < Coming.Count; i++)
        {
            if (Coming[i] is not { } name) continue;
            string file = Path.Combine(dir, name);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            var format = new FORMATETC { cfFormat = (short)DataFormats.GetDataFormat(Contents).Id, dwAspect = DVASPECT.DVASPECT_CONTENT, lindex = i, tymed = TYMED.TYMED_ISTREAM | TYMED.TYMED_HGLOBAL };
            com.GetData(ref format, out var medium);
            try
            {
                using (var to = File.Create(file)) Write(medium, to);
                // Venu d'une autre appli, souvent d'Internet : Windows préviendra avant de lancer un programme
                try { File.WriteAllText(file + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n"); } catch (IOException) { }
            }
            finally { ReleaseStgMedium(ref medium); }
        }
        return Directory.EnumerateFileSystemEntries(dir).ToList();
    }

    private static void Write(STGMEDIUM m, Stream to)
    {
        var buffer = new byte[1 << 16];
        if (m.tymed == TYMED.TYMED_ISTREAM)
        {
            var s = (IStream)Marshal.GetObjectForIUnknown(m.unionmember);
            var count = Marshal.AllocCoTaskMem(4);
            try
            {
                while (true)
                {
                    s.Read(buffer, buffer.Length, count);
                    int n = Marshal.ReadInt32(count);
                    if (n <= 0) break;
                    to.Write(buffer, 0, n);
                }
            }
            finally { Marshal.FreeCoTaskMem(count); Marshal.ReleaseComObject(s); }
        }
        else if (m.tymed == TYMED.TYMED_HGLOBAL)
        {
            long size = (long)GlobalSize(m.unionmember);
            var p = GlobalLock(m.unionmember);
            try
            {
                for (long at = 0; at < size;)
                {
                    int n = (int)Math.Min(buffer.Length, size - at);
                    Marshal.Copy((IntPtr)(p + at), buffer, 0, n);
                    to.Write(buffer, 0, n);
                    at += n;
                }
            }
            finally { GlobalUnlock(m.unionmember); }
        }
        else throw new IOException();
    }

    [DllImport("ole32.dll")] private static extern void ReleaseStgMedium(ref STGMEDIUM m);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(IntPtr h);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(IntPtr h);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(IntPtr h);
}
