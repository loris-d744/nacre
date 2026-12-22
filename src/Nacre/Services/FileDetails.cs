using System.Windows;
using Nacre.Native;

namespace Nacre.Services;

/// <summary>
/// Ce qu'il faut aller chercher dans le fichier pour « Plus d'infos » : dimensions d'une image, durée d'une vidéo ou d'un son,
/// nombre d'éléments d'un dossier. Seulement pour ce qui est à l'écran, sur un fil à part qui s'arrête de lui-même ; la réponse
/// reste dans <see cref="FileEntry.More"/>. Un fichier resté dans le nuage n'est jamais téléchargé pour ça.
/// </summary>
public static class FileDetails
{
    private static readonly Stack<(FileEntry e, Func<bool> wanted)> _jobs = new();
    private static readonly HashSet<FileEntry> _asked = new();
    private static readonly object _lock = new();
    private static readonly List<FileEntry> _done = new();
    private static bool _running;

    /// <summary>Des réponses sont là (fil de l'interface, regroupées).</summary>
    public static event Action<IReadOnlyCollection<FileEntry>>? Ready;

    /// <summary>Le texte s'il est connu, sinon « » en le demandant. <paramref name="wanted"/> : encore à l'écran quand son tour arrive ?</summary>
    public static string Get(FileEntry e, Func<bool> wanted)
    {
        if (e.More is { } known) return known;
        if (e.IsOnline || e.Used != null || !e.IsFolder && !FileRules.IsImage(e.Ext) && !FileRules.IsMedia(e.Ext)) return e.More = "";
        lock (_lock)
        {
            if (!_asked.Add(e)) return "";
            _jobs.Push((e, wanted));
            if (_running) { Monitor.Pulse(_lock); return ""; }
            _running = true;
        }
        var t = new Thread(Loop) { IsBackground = true, Name = "Nacre : infos des fichiers", Priority = ThreadPriority.BelowNormal };
        t.SetApartmentState(ApartmentState.STA); // demandé par les fonctions de Windows qui lisent les fichiers
        t.Start();
        return "";
    }

    private static void Loop()
    {
        while (true)
        {
            FileEntry e;
            Func<bool> wanted;
            lock (_lock)
            {
                while (_jobs.Count == 0)
                    if (!Monitor.Wait(_lock, 4000) && _jobs.Count == 0) { _running = false; return; }
                (e, wanted) = _jobs.Pop();
            }
            bool on = wanted();
            if (on)
            {
                try { e.More = Read(e); }
                catch { e.More = ""; } // illisible, abîmé, accès refusé : simplement rien de plus à dire
            }
            lock (_lock) _asked.Remove(e); // sorti de l'écran : redemandé s'il revient
            if (on && e.More!.Length > 0) Tell(e);
        }
    }

    private static string Read(FileEntry e)
    {
        if (e.IsFolder)
        {
            bool hidden = Files.Options.ShowHidden;
            var skip = FileAttributes.Hidden | FileAttributes.System;
            int n = 0;
            foreach (var i in new DirectoryInfo(e.Path).EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }))
                if ((i.Attributes & FileAttributes.Hidden) == 0 || hidden && (i.Attributes & skip) != skip) n++;
            return FileRules.CountText(n);
        }
        bool image = FileRules.IsImage(e.Ext), sound = FileRules.IsSound(e.Ext);
        var (w, h, ticks) = ShellFiles.MediaFacts(e.Path, image, sound);
        return FileRules.MediaText(w, h, ticks);
    }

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
