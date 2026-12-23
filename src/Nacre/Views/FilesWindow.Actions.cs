using System.Collections.Specialized;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Nacre.Native;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>Ce qu'on fait des fichiers : ouvrir, copier, coller, renommer, supprimer, glisser-déposer, et le clavier.</summary>
public sealed partial class FilesWindow
{
    private QuickLook? _quick;
    /// <summary>Opérations lancées par cette fenêtre et pas encore finies.</summary>
    private int _working;

    private void HookView()
    {
        _view.Open += e => OpenEntry(e);
        _view.OpenAside += e => { if (e.IsFolder) OpenTab(e.Path); };
        _view.SelectionChanged += () => { ShowCount(); PreviewSoon(); _quick?.Follow(Current()); };
        _view.MenuAsked += _ => ShowMenu(null);
        _view.SortAsked += SortBy;
        _view.ZoomAsked += Zoom;
        _view.DragStarted += StartDrag;
        _view.DragOver += (_, e) => DragOverView(e);
        _view.DragLeave += (_, _) => { _view.ShowDrop(-1); };
        _view.Drop += (_, e) => DropInView(e);
        _view.PreviewMouseDown += (_, e) => { if (_rename != null && !_rename.IsMouseOver) EndRename(true); };
        PreviewDragEnter += (_, e) => { if (_dropFavorite != null && Dropped(e.Data).Any(Directory.Exists)) _dropFavorite.Visibility = Visibility.Visible; };
        PreviewDragLeave += (_, e) => { var p = e.GetPosition(this); if (p.X <= 0 || p.Y <= 0 || p.X >= ActualWidth - 1 || p.Y >= ActualHeight - 1) HideDropFavorite(); };
        PreviewDrop += (_, _) => Dispatcher.BeginInvoke(HideDropFavorite);
    }

    /// <summary>Le menu du clic droit, sous la souris ou (au clavier) sous l'élément courant.</summary>
    private void ShowMenu(Rect? at)
    {
        EndRename(true);
        var context = new FileMenuContext(this, _tab.Path, _view.Selection.Selected());
        if (!FileMenu.WantsWindows(context, at == null && Keyboard.Modifiers == ModifierKeys.Shift)) { FileMenu.Build(context).Show(_view, at); return; }
        if (at is not { } r) { ShellMenu.Show(context.Folder, context.Paths); return; }
        var p = _view.PointToScreen(r.BottomLeft);
        ShellMenu.ShowAt(context.Folder, context.Paths, (int)p.X, (int)p.Y);
    }

    /// <summary>Captures (<c>--menus</c>) : le menu du fichier choisi, ou du vide.</summary>
    internal ContextMenu TestMenu(bool background)
    {
        var menu = FileMenu.Build(new FileMenuContext(this, _tab.Path, background ? new List<FileEntry>() : _view.Selection.Selected()));
        menu.Show(_view, new Rect(60, 30, 1, 1));
        return menu;
    }

#if DEBUG
    internal IEnumerable<string> TestNames() => _view.Items.Select(i => i.Name);
    internal void TestSort(string by, bool desc) => SetSort(by, desc);
    internal void TestOpen(string path) => OpenEntry(_view.Items.First(i => i.Path == path));
#endif

    /// <summary>Touche Menu ou Maj + F10.</summary>
    private void MenuByKey(object sender, KeyEventArgs e)
    {
        if (!Menus.IsMenuKey(e) || Keyboard.FocusedElement is TextBox || !_view.IsKeyboardFocusWithin) return;
        e.Handled = true;
        OpenMenuByKey();
    }

    private void OpenMenuByKey()
    {
        int i = _view.Selection.Focus;
        if (Current() is not { } e) { ShowMenu(new Rect(24, 24, 1, 1)); return; }
        if (i < 0 || i >= _view.Items.Count || _view.Items[i] != e) i = _view.Items.ToList().IndexOf(e);
        _view.Reveal(i);
        var name = _view.NamePlace(i);
        ShowMenu(new Rect(name.X, name.Y, 1, Math.Min(name.Height, 28)));
    }

    private void HideDropFavorite() { if (_dropFavorite != null) _dropFavorite.Visibility = Visibility.Collapsed; }

    private List<FileEntry> Chosen => _view.Selection.Selected();
    /// <summary>L'élément courant du clavier, s'il est choisi ; sinon le premier choisi.</summary>
    private FileEntry? Current()
    {
        int f = _view.Selection.Focus;
        return f >= 0 && f < _view.Items.Count && _view.Items[f].Selected ? _view.Items[f] : _view.Items.FirstOrDefault(i => i.Selected);
    }

    // ------------------------------------------------------------ ouvrir

    public void OpenSelection()
    {
        var chosen = Chosen;
        if (chosen.Count == 1) { OpenEntry(chosen[0]); return; }
        if (chosen.Count > 15 && !Confirm(T("Ouvrir {0} éléments ?", chosen.Count), T("Ils vont tous s'ouvrir en même temps."), "Ouvrir")) return;
        foreach (var e in chosen) if (e.IsFolder || IsZip(e)) OpenTab(e.Path); else if (e.InZip) FromZip(e, Launch); else Launch(e.Path);
    }

    private async void OpenEntry(FileEntry e)
    {
        if (e.IsFolder || IsZip(e)) { Navigate(e.Path); return; }
        if (e.InZip)
        {
            // Un programme a souvent besoin des fichiers d'à côté : seul, il ne marcherait pas
            if (e.Ext is ".exe" or ".msi" or ".bat" or ".cmd" or ".ps1")
            {
                if (Confirm(T("Tout extraire d'abord ?"), T("Ce programme est dans un zip : il a sans doute besoin des autres fichiers pour marcher."), "Tout extraire")) ExtractAll();
            }
            else FromZip(e, file => { if (e.Ext == Zips.Ext && Zips.OpensHere) Navigate(file); else Launch(file); });
            return;
        }
        if (e.Ext == ".lnk")
        {
            // Raccourci vers un dossier : on y va, dans cette fenêtre
            string? target = await Task.Run(() => ShellFiles.ShortcutTarget(e.Path) is { Length: > 0 } t && Directory.Exists(t) ? t : null);
            if (target != null) { Navigate(target); return; }
        }
        Launch(e.Path);
    }

    // ------------------------------------------------------------ archives zip

    private static bool IsZip(FileEntry e) => !e.InZip && e.Ext == Zips.Ext && Zips.OpensHere;

    /// <summary>Sort un fichier de l'archive, puis en fait quelque chose.</summary>
    private void FromZip(FileEntry e, Action<string> then) => Unpack(_ => new List<string> { Zips.View(e) }, l => then(l[0]));

    public void ExtractAll() => ExtractAll(_tab.Path);

    /// <summary>Tout le contenu, dans un dossier neuf à côté du zip, qu'on ouvre ensuite.</summary>
    public void ExtractAll(string path)
    {
        if (Zips.Split(path) is not var (zip, _)) return;
        string at = _tab.Path;
        Unpack(p => new List<string> { Zips.ExtractAll(zip, p) }, l =>
        {
            if (_tab.Path == at) Navigate(l[0]); // parti ailleurs entre-temps : on ne le dérange pas
            Say(T("Extrait dans « {0} ».", FileReader.NameOf(l[0])));
        });
    }

    private async void Unpack(Func<Action<int>, List<string>> work, Action<List<string>> then)
    {
        string zip = Zips.Split(Chosen.FirstOrDefault()?.Path ?? "")?.Zip ?? Zips.Split(_tab.Path)?.Zip ?? "";
        long from = Environment.TickCount64;
        void Tell(int percent) { if (Environment.TickCount64 - from > 300) Dispatcher.BeginInvoke(() => { if (_working > 0) Say(T("Extraction… {0} %", percent)); }); }
        List<string>? made = null;
        string? wrong = null;
        bool locked = false;
        _working++;
        try { made = await Task.Run(() => work(Tell)); }
        catch (Zips.LockedException) { locked = true; }
        catch (InvalidDataException) { wrong = T("Ce zip est abîmé, ou compressé d'une façon que Nacre ne connaît pas."); }
        catch (UnauthorizedAccessException) { wrong = T("Windows refuse d'écrire ici."); }
        catch (IOException ex) { wrong = ex.Message; }
        catch (Exception ex) { wrong = T("Impossible d'ouvrir ce fichier."); App.Log(new InvalidOperationException("Zip : " + ex.GetType().Name)); }
        finally { _working--; }
        if (_leaving) { if (_working == 0) Close(); return; }
        _news.Text = "";
        if (locked)
        {
            if (Confirm(T("Ce zip est protégé par un mot de passe"), T("Nacre ne sait pas l'ouvrir. L'Explorateur de Windows peut te demander le mot de passe."), "Ouvrir dans Windows")) Files.OpenInWindows(zip);
        }
        else if (wrong != null) Say(wrong);
        else if (made is { Count: > 0 }) then(made);
    }

    private void Launch(string file)
    {
        try { Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = FileRules.Parent(file) })?.Dispose(); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1155) { OpenWith(file); } // aucune appli pour ce type
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { } // « Non » dans la fenêtre de Windows
        catch (Exception ex) { Say(T("Impossible d'ouvrir ce fichier.")); App.Log(new InvalidOperationException("Ouverture : " + ex.GetType().Name)); }
    }

    /// <summary>« Ouvrir avec » : un fichier d'une archive est d'abord sorti.</summary>
    public void OpenWith(FileEntry e, FileApp? app)
    {
        void Go(string file) { if (app != null) OpenWith(file, app); else OpenWith(file); }
        if (e.InZip) FromZip(e, Go); else Go(e.Path);
    }

    private async void OpenWith(string path, FileApp app)
    {
        bool ok = false;
        try { ok = await FileApps.OpenWithAsync(path, app.Id); } catch (Exception ex) { App.Log(new InvalidOperationException("Ouvrir avec : " + ex.GetType().Name)); }
        if (!ok) Say(T("Impossible d'ouvrir ce fichier."));
    }

    /// <summary>La fenêtre « Partager » de Windows (fichiers seulement : elle refuse les dossiers).</summary>
    public void Share()
    {
        var files = Chosen.Where(e => !e.IsFolder && !e.IsPlace && !e.InZip).Select(e => e.Path).ToList();
        if (files.Count == 0) return;
        try { FileApps.Share(_hwnd, files); }
        catch (Exception ex) { Say(T("Windows n'a pas pu ouvrir le partage.")); App.Log(new InvalidOperationException("Partage : " + ex.GetType().Name)); }
    }

    private void OpenWith(string path) => ShellFiles.Verb(_hwnd, path, "openas");
    public void Properties(string path) { if (!ShellFiles.Verb(_hwnd, path, "properties")) Say(T("Windows n'a pas pu montrer les propriétés.")); }

    /// <summary>Voir le fichier en grand sans l'ouvrir (barre d'espace).</summary>
    public void Look()
    {
        if (_quick != null) { _quick.Close(); return; }
        if (Current() is not { } e) return;
        _quick = new QuickLook(this, e);
        _quick.Closed += (_, _) => { _quick = null; if (!_leaving) { Activate(); _view.Focus(); } };
        _quick.Show();
    }

    /// <summary>Les flèches, pendant l'aperçu en grand : fichier d'à côté.</summary>
    internal void LookNext(int step)
    {
        int i = _view.Selection.Focus + step;
        if (i < 0 || i >= _view.Items.Count) return;
        _view.SelectNames(new[] { _view.Items[i].Path });
    }

    public void SelectAll() { _view.SelectAll(); _view.Focus(); }

    // ------------------------------------------------------------ opérations

    private async void Do(Func<Task<FileOps.Result>> work, string? done, bool select = true)
    {
        _working++;
        FileOps.Result r;
        try { r = await work(); }
        finally { _working--; }
        if (_leaving) { if (_working == 0) Close(); return; }
        if (r.Error != null) Say(r.Error);
        else if (done != null && (r.Step != null || r.Ok)) Say(done, undo: r.Step != null);
        if (select && r.Created.Count > 0 && r.Created.All(p => FileRules.Same(FileRules.Parent(p), _tab.Path))) _tab.Select = r.Created;
        Read(); // sans attendre l'avis de Windows
    }

    private void OnOps() { if (!FileOps.CanUndo) _undo.Visibility = Visibility.Collapsed; }

    public void Undo()
    {
        if (!FileOps.CanUndo) { Say(T("Rien à annuler.")); return; }
        Do(() => FileOps.Undo(_hwnd), T("Action annulée."));
    }

    /// <summary>Peut-on agir sur la sélection ? Jamais sur un disque, un favori de l'accueil ou l'intérieur d'un zip.</summary>
    private List<string> Targets() { var c = Chosen; return c.Any(e => e.IsPlace || e.InZip) ? new() : c.Select(e => e.Path).ToList(); }

    public void Trash()
    {
        var paths = Targets();
        if (paths.Count == 0) return;
        Do(() => FileOps.Delete(_hwnd, paths), paths.Count == 1 ? T("Mis à la corbeille.") : T("{0} éléments mis à la corbeille.", paths.Count), select: false);
    }

    /// <summary>Maj + Suppr : pas de corbeille, donc une vraie question d'abord.</summary>
    private void DeleteForever()
    {
        var paths = Targets();
        if (paths.Count == 0) return;
        string what = paths.Count == 1 ? T("« {0} » sera effacé pour toujours.", Chosen[0].Label) : T("{0} éléments seront effacés pour toujours.", paths.Count);
        if (!Confirm(T("Supprimer définitivement ?"), what + "\n" + T("Rien n'ira dans la corbeille : impossible de revenir en arrière."), "Supprimer définitivement")) return;
        Do(() => FileOps.DeleteForever(_hwnd, paths), T("Supprimé définitivement."), select: false);
    }

    public void NewFolder()
    {
        if (_tab.Path.Length == 0 || _inZip) return;
        string parent = _tab.Path;
        string name = FileRules.FreeName(T("Nouveau dossier"), n => Directory.Exists(Path.Combine(parent, n)) || File.Exists(Path.Combine(parent, n)));
        if (_tab.Query.Length > 0) _search.Text = "";
        _renameWhenRead = Path.Combine(parent, name);
        Do(() => FileOps.NewFolder(_hwnd, parent, name), null);
    }

    /// <summary>Un fichier vide du type choisi, prêt à être renommé.</summary>
    public void NewFile(NewFileType type)
    {
        if (_tab.Path.Length == 0 || _inZip) return;
        string parent = _tab.Path;
        string name = FileRules.FreeName(T("Nouveau") + " " + FileRules.SafeName(type.Name), n => Directory.Exists(Path.Combine(parent, n + type.Ext)) || File.Exists(Path.Combine(parent, n + type.Ext))) + type.Ext;
        if (_tab.Query.Length > 0) _search.Text = "";
        _renameWhenRead = Path.Combine(parent, name);
        Do(() => FileOps.NewFile(_hwnd, parent, name, type), null);
    }

    private bool Confirm(string title, string text, string yes)
    {
        bool ok = false;
        var w = Ui.DarkWindow(this, title, 460);
        w.Topmost = false;
        var go = Ui.Button(T(yes), primary: true);
        var no = Ui.Button(T("Annuler"));
        no.IsCancel = true;
        go.Click += (_, _) => { ok = true; w.Close(); };
        no.Click += (_, _) => w.Close();
        var p = new StackPanel();
        p.Children.Add(Ui.Title(title));
        p.Children.Add(new TextBlock { Text = text, FontSize = 14, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 });
        p.Children.Add(Ui.Buttons(no, go));
        w.Content = Ui.Frame(p);
        w.ShowDialog();
        return ok;
    }

    // ------------------------------------------------------------ renommer

    private TextBox? _rename;
    private FileEntry? _renaming;
    private string? _renameWhenRead;

    public void Rename()
    {
        if (Current() is not { IsPlace: false, InZip: false } e) return;
        EndRename(false);
        int i = _view.Selection.Focus;
        if (i < 0 || _view.Items[i] != e) i = _view.Items.ToList().IndexOf(e);
        _view.Reveal(i);
        // Le défilement a pu commencer : la case se pose une fois l'élément en place
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, async () =>
        {
            if (!Theme.NoAnimation) await Task.Delay(Motion.Time(170) + TimeSpan.FromMilliseconds(20));
            if (i < _view.Items.Count && _view.Items[i] == e && _rename == null) StartRename(e, _view.NamePlace(i));
        });
    }

    private void StartRename(FileEntry e, Rect at)
    {
        _renaming = e;
        var box = _rename = Ui.TextBox(e.Label);
        box.FontSize = 13; box.Padding = new Thickness(4, 3, 4, 3);
        box.SetResourceReference(BackgroundProperty, "MenuBack");
        box.SetResourceReference(BorderBrushProperty, "Accent");
        box.Margin = new Thickness(at.X, at.Y, 0, 0); box.Width = at.Width; box.Height = at.Height;
        box.HorizontalAlignment = HorizontalAlignment.Left; box.VerticalAlignment = VerticalAlignment.Top;
        if (_view.IsGrid) box.HorizontalContentAlignment = HorizontalAlignment.Center;
        Grid.SetRowSpan(box, 2);
        box.PreviewKeyDown += (_, k) =>
        {
            if (k.Key == Key.Enter) { k.Handled = true; EndRename(true); }
            else if (k.Key == Key.Escape) { k.Handled = true; EndRename(false); }
        };
        box.LostKeyboardFocus += (_, _) => { if (box == _rename && !_asking) EndRename(true); };
        _view.Children.Add(box);
        box.Focus();
        box.Select(0, FileRules.BaseLength(e.Label, e.IsFolder));
    }

    private bool _asking;

    private void EndRename(bool keep)
    {
        if (_rename is not { } box || _renaming is not { } e) return;
        string typed = box.Text.TrimEnd(), name = e.Label == e.Name ? typed : typed + e.Name[e.Label.Length..]; // extension cachée : on la garde
        if (keep && name != e.Name)
        {
            string? wrong = FileRules.NameProblem(name);
            string to = Path.Combine(FileRules.Parent(e.Path), name);
            if (wrong == null && !FileRules.Same(to, e.Path) && (File.Exists(to) || Directory.Exists(to))) wrong = "Ce nom existe déjà ici.";
            if (wrong != null)
            {
                Say(T(wrong));
                if (IsActive) { box.Focus(); return; }
                keep = false;
            }
        }
        if (keep && !e.IsFolder && !string.Equals(Path.GetExtension(name), Path.GetExtension(e.Name), StringComparison.OrdinalIgnoreCase))
        {
            _asking = true;
            keep = Confirm(T("Changer l'extension ?"), T("Le fichier risque de ne plus s'ouvrir avec la bonne appli."), "Changer");
            _asking = false;
        }
        (_rename, _renaming) = (null, null);
        _view.Children.Remove(box);
        if (IsActive) _view.Focus();
        if (keep && name != e.Name) Do(() => FileOps.Rename(_hwnd, e.Path, name), T("Renommé."));
    }

    // ------------------------------------------------------------ presse-papiers

    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    private static HashSet<string> _cut = new(StringComparer.OrdinalIgnoreCase);
    private static uint _cutAt;

    public void Copy() => ToClipboard(false);
    public void Cut() => ToClipboard(true);

    private void ToClipboard(bool cut)
    {
        var paths = Targets();
        if (paths.Count == 0 && Chosen is { Count: > 0 } packed && packed.All(e => e.InZip))
        {
            // D'un zip, on ne peut que copier : les fichiers en sortent d'abord
            var from = packed.Select(e => e.Path).ToList();
            Unpack(p => Zips.ToTemp(from, p), l => ToClipboard(l, false));
            return;
        }
        ToClipboard(paths, cut);
    }

    private void ToClipboard(List<string> paths, bool cut)
    {
        if (paths.Count == 0) return;
        try
        {
            // Même format que l'Explorateur : on peut coller chez lui, et lui chez nous
            var data = new DataObject();
            var list = new StringCollection();
            list.AddRange(paths.ToArray());
            data.SetFileDropList(list);
            data.SetData("Preferred DropEffect", new MemoryStream(BitConverter.GetBytes(cut ? 2 : 5)));
            Clipboard.SetDataObject(data, true);
        }
        catch (COMException) { Say(T("Le presse-papiers est occupé : réessaie.")); return; }
        _cut = cut ? new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase) : new(StringComparer.OrdinalIgnoreCase);
        _cutAt = GetClipboardSequenceNumber();
        foreach (var w in Files.Windows) { w.MarkCut(w._tab.All); w._view.Redraw(); }
        Say(paths.Count == 1 ? T(cut ? "Coupé : colle-le où tu veux." : "Copié.") : T(cut ? "{0} éléments coupés." : "{0} éléments copiés.", paths.Count));
    }

    private void MarkCut(List<FileEntry> items) { foreach (var e in items) e.Cut = _cut.Count > 0 && _cut.Contains(e.Path); }

    /// <summary>Autre chose a été copié entre-temps : plus rien n'est « coupé ».</summary>
    private void CheckClipboard()
    {
        if (_cut.Count == 0 || GetClipboardSequenceNumber() == _cutAt) return;
        _cut = new(StringComparer.OrdinalIgnoreCase);
        foreach (var w in Files.Windows) { w.MarkCut(w._tab.All); w._view.Redraw(); }
    }

    public static bool CanPaste { get { try { return Incoming.Has(Clipboard.GetDataObject()); } catch (COMException) { return false; } } }

    public void Paste()
    {
        if (_tab.Path.Length == 0) return;
        if (_inZip) { Say(T("On ne peut rien ajouter dans un zip.")); return; }
        List<string> from;
        bool move;
        try
        {
            var data = Clipboard.GetDataObject();
            var what = Incoming.From(data);
            if (what.NeedsSaving) { SaveInto(data!, what, _tab.Path); return; }
            from = what.Paths;
            var bytes = new byte[4];
            move = data?.GetData("Preferred DropEffect") is MemoryStream m && m.Read(bytes, 0, 4) == 4 && (BitConverter.ToInt32(bytes) & 2) != 0 && (BitConverter.ToInt32(bytes) & 1) == 0 && !what.Virtual;
        }
        catch (COMException) { Say(T("Le presse-papiers est occupé : réessaie.")); return; }
        if (from.Count == 0) return;
        string to = _tab.Path;
        if (from.Any(f => FileRules.Same(f, to) || FileRules.IsInside(to, f))) { Say(T("Impossible de mettre un dossier dans lui-même.")); return; }
        if (move && from.All(f => FileRules.Same(FileRules.Parent(f), to))) return; // déjà là
        Do(async () =>
        {
            var r = await (move ? FileOps.Move(_hwnd, from, to) : FileOps.Copy(_hwnd, from, to));
            if (move && r.Ok) try { Clipboard.Clear(); } catch (COMException) { } // déplacés : plus rien à recoller
            return r;
        }, Told(move, from.Count));
    }

    private static string Told(bool move, int n) => n == 1 ? T(move ? "Déplacé." : "Copié.") : T(move ? "{0} éléments déplacés." : "{0} éléments copiés.", n);

    public void CopyPath(string path) { try { Clipboard.SetText(path); Say(T("Chemin copié.")); } catch (COMException) { Say(T("Le presse-papiers est occupé : réessaie.")); } }

    // ------------------------------------------------------------ glisser-déposer

    private static List<string> Dropped(IDataObject? data) => Incoming.From(data).Paths;

    private void StartDrag()
    {
        var paths = Chosen.Select(e => e.Path).ToArray();
        if (paths.Length == 0) return;
        bool packed = Chosen.Any(e => e.InZip);
        if (packed)
        {
            // Les fichiers doivent exister avant d'être glissés : seulement si c'est rapide
            if (Chosen.Any(e => e.IsFolder) || Chosen.Sum(e => e.Size) > 80_000_000) { Say(T("Pour sortir un dossier ou un gros fichier : copie-le, ou « Tout extraire ».")); return; }
            var before = Mouse.OverrideCursor;
            Mouse.OverrideCursor = Cursors.Wait;
            try { paths = Zips.ToTemp(paths).ToArray(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or Zips.LockedException) { Say(T("Impossible de sortir ce fichier du zip.")); return; }
            finally { Mouse.OverrideCursor = before; }
        }
        bool place = Chosen.Any(e => e.IsPlace);
        var data = new DataObject(DataFormats.FileDrop, paths);
        try { DragDrop.DoDragDrop(_view, data, place ? DragDropEffects.Link : packed ? DragDropEffects.Copy : DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        catch (COMException) { }
        // On ne supprime jamais nous-mêmes les originaux : qui reçoit fait le travail avec les fonctions de Windows
        HideDropFavorite();
        _view.ShowDrop(-1);
    }

    private static (FileRules.Drop what, List<string> from) Plan(DragEventArgs e, string target)
    {
        var data = Incoming.From(e.Data);
        var from = data.Paths;
        if (target.Length == 0 || Zips.Contains(target)) return (FileRules.Drop.None, from);
        // Pas encore sur le disque (zip ouvert dans Windows, téléphone, mail) : toujours une copie
        if (data.Virtual) return ((e.AllowedEffects & DragDropEffects.Copy) != 0 && data.Count > 0 && Directory.Exists(target) ? FileRules.Drop.Copy : FileRules.Drop.None, from);
        bool ctrl = (e.KeyStates & DragDropKeyStates.ControlKey) != 0, shift = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0;
        var what = FileRules.DropEffect(from, target, ctrl, shift);
        if (what == FileRules.Drop.Move && (e.AllowedEffects & DragDropEffects.Move) == 0) what = FileRules.Drop.Copy;
        if (what == FileRules.Drop.Copy && (e.AllowedEffects & DragDropEffects.Copy) == 0) what = FileRules.Drop.None;
        return (what, from);
    }

    private static DragDropEffects Show(FileRules.Drop d) => d switch { FileRules.Drop.Move => DragDropEffects.Move, FileRules.Drop.Copy => DragDropEffects.Copy, _ => DragDropEffects.None };

    private void DragOverView(DragEventArgs e)
    {
        e.Handled = true;
        int i = _view.FolderAt(e.GetPosition(_view));
        var (what, _) = Plan(e, i >= 0 ? _view.Items[i].Path : _tab.Path);
        _view.ShowDrop(what == FileRules.Drop.None ? -1 : i);
        e.Effects = Show(what);
    }

    private void DropInView(DragEventArgs e)
    {
        e.Handled = true;
        int i = _view.FolderAt(e.GetPosition(_view));
        _view.ShowDrop(-1);
        DropInto(e, i >= 0 ? _view.Items[i].Path : _tab.Path);
    }

    private void DropInto(DragEventArgs e, string target)
    {
        var (what, from) = Plan(e, target);
        // « Copie » même pour un déplacement : c'est nous qui déplaçons ; répondre « Déplacement » dirait à l'autre appli d'effacer ses originaux
        e.Effects = what == FileRules.Drop.None ? DragDropEffects.None : DragDropEffects.Copy & e.AllowedEffects;
        if (what == FileRules.Drop.None) return;
        if (Incoming.From(e.Data) is { NeedsSaving: true } coming) { SaveInto(e.Data, coming, target); return; }
        bool move = what == FileRules.Drop.Move;
        // Après le retour de l'évènement : l'appli d'où ça vient n'attend pas la fin de la copie
        Dispatcher.BeginInvoke(() => Do(() => move ? FileOps.Move(_hwnd, from, target) : FileOps.Copy(_hwnd, from, target), Told(move, from.Count)));
    }

    /// <summary>Pièce jointe, image d'un navigateur… : l'autre appli donne le contenu maintenant, puis Windows le range comme une copie.</summary>
    private void SaveInto(IDataObject data, Incoming coming, string target)
    {
        List<string> saved;
        var before = Mouse.OverrideCursor;
        Mouse.OverrideCursor = Cursors.Wait;
        try { saved = coming.Save(data); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or InvalidCastException) { Say(T("Impossible de prendre ce fichier : enregistre-le depuis son appli.")); return; }
        finally { Mouse.OverrideCursor = before; }
        if (saved.Count > 0) Dispatcher.BeginInvoke(() => Do(() => FileOps.Copy(_hwnd, saved, target), Told(false, saved.Count)));
    }

    /// <summary>Un bouton (favori, disque, morceau d'adresse) qui accepte les fichiers qu'on y dépose.</summary>
    private void DropOn(Button b, Func<string> path)
    {
        Brush? before = null;
        bool lit = false;
        void Light(bool on)
        {
            if (on == lit) return;
            lit = on;
            if (on) { before = b.Background; b.SetResourceReference(BackgroundProperty, "AccentSoft"); } else b.Background = before;
        }
        b.DragOver += (_, e) => { e.Handled = true; var (what, _) = Plan(e, path()); e.Effects = Show(what); Light(what != FileRules.Drop.None); };
        b.DragLeave += (_, _) => Light(false);
        b.Drop += (_, e) => { e.Handled = true; Light(false); DropInto(e, path()); };
    }

    // ------------------------------------------------------------ clavier

    private void OnKeys(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        bool typing = Keyboard.FocusedElement is TextBox;
        Action? act = (mods, key) switch
        {
            (ModifierKeys.Control, Key.T) => () => OpenTab(""),
            (ModifierKeys.Control, Key.N) => () => Files.Open(_tab.Path, newWindow: true),
            (ModifierKeys.Control, Key.W) => () => CloseTab(_tab),
            (ModifierKeys.Control, Key.Tab) => () => Pick(_tabs[(_tabs.IndexOf(_tab) + 1) % _tabs.Count]),
            (ModifierKeys.Control | ModifierKeys.Shift, Key.Tab) => () => Pick(_tabs[(_tabs.IndexOf(_tab) + _tabs.Count - 1) % _tabs.Count]),
            (ModifierKeys.Control, Key.L) or (ModifierKeys.Alt, Key.D) => EditAddress,
            (ModifierKeys.Control, Key.F) or (ModifierKeys.Control, Key.E) or (ModifierKeys.None, Key.F3) => () => { _search.Focus(); _search.SelectAll(); },
            (ModifierKeys.Control | ModifierKeys.Shift, Key.N) => NewFolder,
            (ModifierKeys.Alt, Key.Left) => Back,
            (ModifierKeys.Alt, Key.Right) => Forward,
            (ModifierKeys.Alt, Key.Up) => Up,
            (ModifierKeys.Alt, Key.P) => TogglePreview,
            (ModifierKeys.None, Key.F5) or (ModifierKeys.Control, Key.R) => Reload,
            (ModifierKeys.None, Key.Enter) when _search.IsKeyboardFocused => SearchDeep,
            (ModifierKeys.None, Key.Escape or Key.Down) when _search.IsKeyboardFocused => () => { if (key == Key.Escape) _search.Text = ""; _view.Focus(); },
            _ => null,
        };
        if (act == null && !typing)
            act = (mods, key) switch
            {
                (ModifierKeys.None, Key.Enter) => OpenSelection,
                (ModifierKeys.None, Key.Back) => Back,
                (ModifierKeys.None, Key.F2) => Rename,
                (ModifierKeys.None, Key.Space) when !_view.Typing => Look,
                (ModifierKeys.None, Key.Delete) => Trash,
                (ModifierKeys.Shift, Key.Delete) => DeleteForever,
                (ModifierKeys.Control, Key.A) => SelectAll,
                (ModifierKeys.Control, Key.C) => Copy,
                (ModifierKeys.Control, Key.X) => Cut,
                (ModifierKeys.Control, Key.V) => Paste,
                (ModifierKeys.Control, Key.Z) => Undo,
                (ModifierKeys.Alt, Key.Enter) => () => { if (Current() is { } c) { if (!c.InZip) Properties(c.Path); } else if (_tab.Path.Length > 0 && !_inZip) Properties(_tab.Path); },
                (ModifierKeys.None, Key.Escape) => () => { _view.Selection.Clear(); _view.Redraw(); ShowCount(); PreviewSoon(); },
                _ => null,
            };
        if (act == null) return;
        e.Handled = true;
        act();
    }
}
