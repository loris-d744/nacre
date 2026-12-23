using System.Windows;
using Nacre.Native;
using static Nacre.Native.ShellFiles;

namespace Nacre.Services;

/// <summary>
/// Copier, déplacer, renommer, supprimer : toujours par <c>IFileOperation</c>, la fonction de l'Explorateur. Windows montre
/// l'avancement, demande quoi faire quand un nom existe déjà (jamais d'écrasement silencieux) et demande les droits
/// administrateur s'il les faut. Supprimer = corbeille ; <see cref="DeleteForever"/> n'est appelé qu'après une confirmation.
/// <para>Chaque opération a son propre fil : l'interface n'attend jamais. Ce qui a été fait est noté pour <see cref="Undo"/>.</para>
/// </summary>
public static class FileOps
{
    private const uint AllowUndo = 0x40, NoConfirmMkDir = 0x200, RenameOnCollision = 0x8, NoConfirmation = 0x10,
        NukeWarning = 0x4000, ElevationPrompt = 0x00040000, RecycleOnDelete = 0x00080000;
    /// <summary>Corbeille ; si le disque n'en a pas (clé USB, réseau), Windows prévient que ce sera définitif.</summary>
    private const uint ToBin = AllowUndo | RecycleOnDelete | NukeWarning;

    private static readonly List<UndoStep> _undo = new();
    private static int _running;

    /// <summary>Une copie, un déplacement… est en cours.</summary>
    public static bool Busy => Volatile.Read(ref _running) > 0;
    public static bool CanUndo => _undo.Count > 0;
    public static UndoStep? Last => _undo.Count > 0 ? _undo[^1] : null;

    /// <summary>L'annulation possible a changé, ou une opération vient de finir (fil de l'interface).</summary>
    public static event Action? Changed;

    /// <summary>Le résultat d'une opération.</summary>
    /// <param name="Created">Les chemins d'arrivée (à sélectionner).</param>
    public sealed record Result(bool Ok, IReadOnlyList<string> Created, string? Error, UndoStep? Step);

    public static Task<Result> Copy(IntPtr owner, IReadOnlyList<string> from, string to) => Run(owner, UndoKind.Copy, AllowUndo | NoConfirmMkDir, from, (op, s, items) =>
    {
        var dest = Item(to);
        foreach (var (_, item) in items) op.CopyItem(item, dest, null, null);
    }, to, renames: from.All(f => FileRules.Same(FileRules.Parent(f), to))); // collée à côté de l'original : un autre nom, sans question

    public static Task<Result> Move(IntPtr owner, IReadOnlyList<string> from, string to) => Run(owner, UndoKind.Move, AllowUndo | NoConfirmMkDir, from, (op, s, items) =>
    {
        var dest = Item(to);
        foreach (var (_, item) in items) op.MoveItem(item, dest, null, null);
    }, to);

    public static Task<Result> Rename(IntPtr owner, string path, string name) => Run(owner, UndoKind.Rename, AllowUndo, new[] { path },
        (op, s, items) => op.RenameItem(items[0].item, name, null), FileRules.Parent(path));

    public static Task<Result> NewFolder(IntPtr owner, string parent, string name) => Run(owner, UndoKind.New, AllowUndo | NoConfirmMkDir, Array.Empty<string>(),
        (op, s, items) => op.NewItem(Item(parent), 0x10 /* dossier */, name, null, null), parent);

    /// <summary>Crée un fichier vide, ou d'après le modèle ou le contenu de départ de son type.</summary>
    public static async Task<Result> NewFile(IntPtr owner, string parent, string name, NewFileType type)
    {
        var r = await Run(owner, UndoKind.New, AllowUndo, Array.Empty<string>(), (op, s, items) => op.NewItem(Item(parent), 0x80 /* fichier ordinaire */, name, type.Template, null), parent);
        if (type.Data != null && r.Ok && r.Created.FirstOrDefault() is { } file)
            try { await File.WriteAllBytesAsync(file, type.Data); } catch (Exception ex) { return r with { Error = Message(ex.HResult) }; }
        return r;
    }

    /// <summary>Met à la corbeille.</summary>
    public static Task<Result> Delete(IntPtr owner, IReadOnlyList<string> paths) => Run(owner, UndoKind.Delete, ToBin, paths, (op, s, items) =>
    {
        foreach (var (_, item) in items) op.DeleteItem(item, null);
    }, null);

    /// <summary>Supprime sans corbeille. L'appelant a déjà fait confirmer : c'est la seule opération sans retour.</summary>
    public static Task<Result> DeleteForever(IntPtr owner, IReadOnlyList<string> paths) => Run(owner, UndoKind.Delete, NoConfirmation, paths, (op, s, items) =>
    {
        foreach (var (_, item) in items) op.DeleteItem(item, null);
    }, null, record: false);

    // ------------------------------------------------------------ annuler

    /// <summary>Défait la dernière action : remet à sa place, reprend de la corbeille, ou met la copie à la corbeille.</summary>
    public static async Task<Result> Undo(IntPtr owner)
    {
        if (Last is not { } step) return new Result(false, Array.Empty<string>(), null, null);
        _undo.RemoveAt(_undo.Count - 1);
        Changed?.Invoke();
        var there = step.Items.Where(i => File.Exists(i.To) || Directory.Exists(i.To)).ToList();
        if (there.Count == 0) return new Result(false, Array.Empty<string>(), T("Impossible d'annuler : les fichiers ne sont plus là."), null);

        if (step.Kind is UndoKind.Copy or UndoKind.New)
            return await Run(owner, UndoKind.Delete, ToBin, there.Select(i => i.To).ToList(), (op, s, items) => { foreach (var (_, item) in items) op.DeleteItem(item, null); }, null, record: false);

        var back = there.ToDictionary(i => i.To, i => i.From, StringComparer.OrdinalIgnoreCase);
        var r = await Run(owner, UndoKind.Move, AllowUndo | NoConfirmMkDir, there.Select(i => i.To).ToList(), (op, s, items) =>
        {
            foreach (var (path, item) in items)
            {
                string home = FileRules.Parent(back[path]);
                Directory.CreateDirectory(home); // le dossier d'origine a pu partir entre-temps
                op.MoveItem(item, Item(home), Path.GetFileName(back[path]), null);
            }
        }, null, record: false);
        if (step.Kind == UndoKind.Delete) foreach (var i in there) ForgetInBin(i.To);
        return r;
    }

    /// <summary>
    /// La corbeille garde deux fichiers par élément : <c>$R…</c> (le contenu, qu'on vient de reprendre) et <c>$I…</c> (d'où il
    /// venait). Le second ne sert plus à rien : il est retiré, comme le fait l'Explorateur.
    /// </summary>
    private static void ForgetInBin(string recycled)
    {
        try
        {
            string name = Path.GetFileName(recycled);
            if (!name.StartsWith("$R", StringComparison.OrdinalIgnoreCase) || !recycled.Contains(@"\$Recycle.Bin\", StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(recycled) || Directory.Exists(recycled)) return; // toujours dans la corbeille
            string note = Path.Combine(Path.GetDirectoryName(recycled)!, "$I" + name[2..]);
            if (File.Exists(note)) File.Delete(note);
        }
        catch { } // sans importance : Windows fait le ménage
    }

    // ------------------------------------------------------------ une opération

    private delegate void Fill(IFileOperation op, Sink sink, List<(string path, IShellItem item)> items);

    private static Task<Result> Run(IntPtr owner, UndoKind kind, uint flags, IReadOnlyList<string> paths, Fill fill, string? target, bool renames = false, bool record = true)
    {
        var done = new TaskCompletionSource<Result>();
        Interlocked.Increment(ref _running);
        // Fil au premier plan : si Nacre se ferme, une copie commencée va jusqu'au bout
        var thread = new Thread(() =>
        {
            Result r;
            try { r = Do(owner, kind, flags | ElevationPrompt | (renames ? RenameOnCollision : 0), paths, fill, target, record); }
            catch (Exception ex) { r = new Result(false, Array.Empty<string>(), Message(ex.HResult), null); }
            Finish(r, done);
        }) { IsBackground = false, Name = "Nacre : fichiers" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static void Finish(Result r, TaskCompletionSource<Result> done)
    {
        Interlocked.Decrement(ref _running);
        var ui = Application.Current?.Dispatcher;
        if (ui == null || ui.HasShutdownStarted) { done.TrySetResult(r); return; }
        ui.BeginInvoke(() =>
        {
            if (r.Step != null) { _undo.Add(r.Step); if (_undo.Count > 50) _undo.RemoveAt(0); }
            done.TrySetResult(r);
            Changed?.Invoke();
        });
    }

    private static Result Do(IntPtr owner, UndoKind kind, uint flags, IReadOnlyList<string> paths, Fill fill, string? target, bool record)
    {
        var op = NewOperation();
        var sink = new Sink();
        try
        {
            // Les noms déjà là avant : ce qui les remplace ou s'y fond ne pourra pas être défait
            var before = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (target != null && kind is UndoKind.Copy or UndoKind.Move)
            {
                // Venus d'un zip ou d'un téléphone : le nom d'arrivée ne se devine pas toujours, tout ce qui est déjà là compte
                if (paths.Any(p => !Path.Exists(p)) && Directory.Exists(target)) before.UnionWith(Directory.EnumerateFileSystemEntries(target!));
                foreach (var p in paths)
                {
                    var there = Path.Combine(target!, Path.GetFileName(FileRules.Clean(p)));
                    if (File.Exists(there) || Directory.Exists(there)) before.Add(there);
                }
            }
            op.SetOperationFlags(flags);
            if (owner != IntPtr.Zero) op.SetOwnerWindow(owner);
            op.Advise(sink, out uint cookie);
            var items = paths.Select(p => (path: p, item: Item(p))).ToList();
            foreach (var p in paths) sink.Wanted.Add(FileRules.Clean(p));
            fill(op, sink, items);
            int hr = op.PerformOperations();
            op.GetAnyOperationsAborted(out bool aborted);
            op.Unadvise(cookie);
            var step = record ? FileRules.Plan(kind, sink.Done.Select(d => new FileRules.Done(d.from, d.to, before.Contains(d.to)))) : null;
            var created = sink.Done.Select(d => d.to).Where(p => p.Length > 0).ToList();
            // Arrêté par l'utilisateur (0x80270000 et 0x800704C7) : pas une erreur
            bool cancelled = aborted || hr is unchecked((int)0x80270000) or unchecked((int)0x800704C7);
            int fail = hr < 0 && !cancelled ? hr : sink.Error;
            return new Result(fail == 0 && !cancelled, created, fail != 0 && !cancelled ? Message(fail) : null, step);
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(op); }
    }

    private static string Message(int hr)
    {
        var text = System.Runtime.InteropServices.Marshal.GetExceptionForHR(hr)?.Message;
        return string.IsNullOrWhiteSpace(text) ? T("Windows n'a pas pu terminer.") : text.Split('\n')[0].Trim();
    }

    /// <summary>Windows raconte ici ce qu'il fait, élément par élément.</summary>
    private sealed class Sink : IFileOperationProgressSink
    {
        /// <summary>Les éléments demandés : ce qui se passe à l'intérieur d'un dossier ne compte pas à part.</summary>
        public readonly HashSet<string> Wanted = new(StringComparer.OrdinalIgnoreCase);
        public readonly List<(string from, string to)> Done = new();
        public int Error;

        private int Note(IShellItem? item, IShellItem? created, int hr)
        {
            if (hr < 0) { if (hr is not (unchecked((int)0x80270000) or unchecked((int)0x800704C7)) && Error == 0) Error = hr; return 0; }
            var from = item == null ? "" : FileRules.Clean(PathOf(item) ?? NameOf(item) ?? "");
            if (item != null && !Wanted.Contains(from)) return 0;
            Done.Add((from, PathOf(created) ?? ""));
            return 0;
        }

        public int PostRenameItem(uint flags, IShellItem item, string? newName, int hr, IShellItem? created) => Note(item, created, hr);
        public int PostMoveItem(uint flags, IShellItem item, IShellItem folder, string? newName, int hr, IShellItem? created) => Note(item, created, hr);
        public int PostCopyItem(uint flags, IShellItem item, IShellItem folder, string? newName, int hr, IShellItem? created) => Note(item, created, hr);
        public int PostDeleteItem(uint flags, IShellItem item, int hr, IShellItem? created) => Note(item, created, hr);
        public int PostNewItem(uint flags, IShellItem folder, string? newName, string? template, uint attributes, int hr, IShellItem? created) => Note(null, created, hr);
        public int StartOperations() => 0;
        public int FinishOperations(int hr) => 0;
        public int PreRenameItem(uint flags, IShellItem item, string? newName) => 0;
        public int PreMoveItem(uint flags, IShellItem item, IShellItem folder, string? newName) => 0;
        public int PreCopyItem(uint flags, IShellItem item, IShellItem folder, string? newName) => 0;
        public int PreDeleteItem(uint flags, IShellItem item) => 0;
        public int PreNewItem(uint flags, IShellItem folder, string? newName) => 0;
        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }
}
