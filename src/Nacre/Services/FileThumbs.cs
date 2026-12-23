using System.Collections.Concurrent;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nacre.Native;

namespace Nacre.Services;

/// <summary>
/// Icônes et miniatures de l'explorateur, demandées seulement pour ce qui est à l'écran. Deux fils à part les préparent (la
/// dernière demandée d'abord : c'est ce qu'on regarde) et s'arrêtent d'eux-mêmes ; une mémoire bornée garde les plus récentes.
/// Un fichier resté dans le nuage n'est jamais téléchargé pour ça.
/// </summary>
public static class FileThumbs
{
    private const long MaxBytes = 64L * 1024 * 1024;
    private const int Workers = 2, IdleMs = 4000;

    private sealed class Cached { public ImageSource? Image; public long Bytes; public LinkedListNode<string> Node = null!; }
    private sealed record Job(FileEntry Entry, int Px, string Key, Func<bool> Wanted);

    private static readonly Dictionary<string, Cached> _cache = new();
    private static readonly LinkedList<string> _recent = new();
    private static long _bytes;
    private static readonly ConcurrentDictionary<string, ImageSource?> _icons = new();
    private static readonly Stack<Job> _jobs = new();
    private static readonly HashSet<string> _asked = new();
    private static readonly object _lock = new();
    private static int _threads;
    private static int _epoch;

    /// <summary>Des images sont prêtes (fil de l'interface, regroupées).</summary>
    public static event Action<IReadOnlyCollection<FileEntry>>? Ready;
    private static readonly List<FileEntry> _done = new();

    /// <summary>Un dossier sans icône particulière, pour l'icône commune à tous.</summary>
    private static readonly string PlainFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private static string Key(FileEntry e, int px) => $"{px}|{e.Path}|{e.Size}|{e.Modified.Ticks}";
    /// <summary>Son icône lui est propre : programme, raccourci, dossier personnalisé (Windows le marque « lecture seule » ou « système »).</summary>
    private static bool OwnIcon(FileEntry e) => !e.InZip && (e.IsPlace || e.IsFolder && (e.Attributes & (FileAttributes.ReadOnly | FileAttributes.System)) != 0 || e.Ext is ".exe" or ".lnk" or ".ico" or ".url" or ".scr" or ".cur" or ".ani");
    private static ImageSource? Generic(FileEntry e, int px) => ShellIcons.Icon(e.IsFolder ? PlainFolder : e.InZip ? Zips.IconSample(e.Ext) : e.Path, px);
    private static string IconKey(FileEntry e, int px) => $"{px}|{(e.IsFolder ? "/" : e.Ext)}";

    /// <summary>
    /// L'image à montrer maintenant : la miniature si elle est prête, sinon l'icône du type de fichier (ou rien), en
    /// demandant ce qui manque. <paramref name="wanted"/> : encore à l'écran quand son tour arrive ?
    /// </summary>
    public static ImageSource? Get(FileEntry e, int px, Func<bool> wanted)
    {
        string key = Key(e, px);
        lock (_lock)
        {
            if (_cache.TryGetValue(key, out var c))
            {
                _recent.Remove(c.Node);
                _recent.AddFirst(c.Node);
                if (c.Image != null) return c.Image;
            }
            else if (_asked.Add(key))
            {
                _jobs.Push(new Job(e, px, key, wanted));
                if (_threads < Workers) { _threads++; Start(); }
                else Monitor.Pulse(_lock);
            }
        }
        return _icons.GetValueOrDefault(IconKey(e, px));
    }

    /// <summary>Plus aucune fenêtre de fichiers : la mémoire est rendue.</summary>
    public static void Clear()
    {
        lock (_lock) { _cache.Clear(); _recent.Clear(); _jobs.Clear(); _asked.Clear(); _bytes = 0; _epoch++; }
        _icons.Clear();
    }

    /// <summary>Une seule image, pour l'aperçu (fil à part). Miniature si possible, sinon icône.</summary>
    public static Task<ImageSource?> Large(FileEntry e, int px)
    {
        var done = new TaskCompletionSource<ImageSource?>();
        var t = new Thread(() =>
        {
            try { done.SetResult(e.InZip ? Generic(e, Math.Min(px, 256)) : (e.IsPlace ? null : ShellIcons.Thumbnail(e.Path, px, e.IsOnline)) ?? ShellIcons.Icon(e.Path, Math.Min(px, 256))); }
            catch { done.TrySetResult(null); }
        }) { IsBackground = true, Name = "Nacre : aperçu" };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        return done.Task;
    }

    private static void Start()
    {
        var t = new Thread(Loop) { IsBackground = true, Name = "Nacre : miniatures", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA); // demandé par les fonctions d'icônes de Windows
        t.Start();
    }

    private static void Loop()
    {
        while (true)
        {
            Job job;
            int epoch;
            lock (_lock)
            {
                while (_jobs.Count == 0)
                    if (!Monitor.Wait(_lock, IdleMs) && _jobs.Count == 0) { _threads--; return; } // plus rien à faire : le fil s'arrête
                job = _jobs.Pop();
                epoch = _epoch;
            }
            bool wanted;
            try { wanted = job.Wanted(); } catch { wanted = false; }
            if (!wanted) { lock (_lock) _asked.Remove(job.Key); continue; } // sorti de l'écran : redemandé s'il revient

            var e = job.Entry;
            ImageSource? img = null;
            try
            {
                string icon = IconKey(e, job.Px);
                bool own = OwnIcon(e);
                // D'abord l'icône du type, vite montrée ; la miniature suit
                if (!own && !_icons.ContainsKey(icon)) { _icons[icon] = Generic(e, job.Px); Tell(e); }
                if (own) img = ShellIcons.Icon(e.Path, job.Px);
                else if (!e.InZip && (!e.IsFolder || job.Px > 48)) img = ShellIcons.Thumbnail(e.Path, job.Px, e.IsOnline);
            }
            catch (Exception ex) { App.Log(new InvalidOperationException("Miniature : " + ex.GetType().Name)); } // jamais le nom du fichier
            lock (_lock)
            {
                _asked.Remove(job.Key);
                if (epoch != _epoch) continue; // fenêtre fermée entre-temps
                Keep(job.Key, img);
            }
            if (img != null) Tell(e);
        }
    }

    private static void Keep(string key, ImageSource? img)
    {
        if (_cache.ContainsKey(key)) return;
        var c = new Cached { Image = img, Bytes = img is BitmapSource b ? (long)b.PixelWidth * b.PixelHeight * 4 : 64 };
        c.Node = _recent.AddFirst(key);
        _cache[key] = c;
        _bytes += c.Bytes;
        while (_bytes > MaxBytes && _recent.Last is { } last)
        {
            _bytes -= _cache[last.Value].Bytes;
            _cache.Remove(last.Value);
            _recent.RemoveLast();
        }
    }

    /// <summary>Prévient l'interface, une fois pour toutes les images prêtes d'ici là.</summary>
    private static void Tell(FileEntry e)
    {
        lock (_done)
        {
            _done.Add(e);
            if (_done.Count > 1) return;
        }
        Application.Current?.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () =>
        {
            List<FileEntry> ready;
            lock (_done) { ready = _done.ToList(); _done.Clear(); }
            Ready?.Invoke(ready);
        });
    }
}
