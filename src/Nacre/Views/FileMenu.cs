using System.Windows.Controls;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>Ce sur quoi porte le clic droit : le dossier montré et les éléments choisis (aucun : clic dans le vide).</summary>
/// <param name="Folder">Le dossier ouvert (« » sur l'accueil).</param>
public sealed record FileMenuContext(FilesWindow Window, string Folder, IReadOnlyList<FileEntry> Items)
{
    public FileEntry? One => Items.Count == 1 ? Items[0] : null;
    public bool HasPlaces => Items.Any(i => i.IsPlace);
    /// <summary>À l'intérieur d'un zip : on lit et on copie, rien d'autre.</summary>
    public bool InZip => Items.Count > 0 ? Items.Any(i => i.InZip) : Zips.Contains(Folder);
    public List<string> Paths => Items.Select(i => i.Path).ToList();
}

/// <summary>
/// Le menu du clic droit de l'explorateur : une rangée de boutons (couper, copier, renommer, partager, corbeille), les
/// lignes de Nacre, puis « Autres applis », qui va chercher à la demande ce que Windows et les autres applis ajoutent
/// (<see cref="ShellMenu"/>). Toutes les actions sont des méthodes publiques de <see cref="FilesWindow"/>.
/// </summary>
public static class FileMenu
{
    /// <summary>Interrupteur coupé, ou Maj + clic droit : le menu de Windows à la place.</summary>
    public static bool WantsWindows(FileMenuContext c, bool shift) => !c.InZip && (shift || !Theme.Current.Menus) && (c.Items.Count > 0 || c.Folder.Length > 0);

    public static ContextMenu Build(FileMenuContext c)
    {
        var menu = new ContextMenu();
        if (c.InZip) Packed(menu, c);
        else if (c.Items.Count == 0) Background(menu, c); else Selection(menu, c);
        return menu.Done();
    }

    /// <summary>Dans une archive zip.</summary>
    private static void Packed(ContextMenu menu, FileMenuContext c)
    {
        var w = c.Window;
        if (c.Items.Count > 0)
        {
            menu.Add("Ouvrir", "\uE8E5", w.OpenSelection, "Entrée");
            if (c.One is { IsFolder: false } file) { OpenWith(menu, w, file); menu.Add("Aperçu", "\uE7B3", w.Look, "Espace"); }
            menu.Add("Copier", "\uE8C8", w.Copy, "Ctrl+C");
        }
        else
        {
            w.AddViewChoices(menu.Sub("Affichage", "\uE890"));
            w.AddSortChoices(menu.Sub("Trier par", "\uE8CB"));
            menu.Add("Tout sélectionner", "\uE8B3", w.SelectAll, "Ctrl+A");
        }
        menu.Line();
        menu.Add("Tout extraire", "\uE8B7", () => w.ExtractAll(c.One?.Path ?? c.Folder));
    }

    private static void Selection(ContextMenu menu, FileMenuContext c)
    {
        var w = c.Window;
        if (!c.HasPlaces)
        {
            menu.Tile("Couper", "\uE8C6", w.Cut, "Ctrl+X");
            menu.Tile("Copier", "\uE8C8", w.Copy, "Ctrl+C");
            menu.Tile("Renommer", "\uE8AC", w.Rename, "F2", c.One != null);
            menu.Tile("Partager", "\uE72D", w.Share, null, c.Items.All(i => !i.IsFolder));
            menu.Tile("Corbeille", "\uE74D", w.Trash, "Suppr");
            menu.Line();
        }

        menu.Add("Ouvrir", "\uE8E5", w.OpenSelection, "Entrée");
        if (c.One is { } one)
        {
            if (one.IsFolder)
            {
                menu.Add("Ouvrir dans un nouvel onglet", "\uE7C3", () => w.OpenTab(one.Path));
                menu.Add("Ouvrir dans une nouvelle fenêtre", "\uE78B", () => Files.Open(one.Path, newWindow: true));
            }
            else
            {
                if (one.Ext == Zips.Ext) menu.Add("Tout extraire", "\uE8B7", () => w.ExtractAll(one.Path));
                OpenWith(menu, w, one);
                menu.Add("Aperçu", "\uE7B3", w.Look, "Espace");
            }
            if (w.IsSearching) menu.Add("Ouvrir l'emplacement du fichier", "\uE838", () => Files.Reveal(one.Path));
            menu.Line();
            menu.Add("Copier le chemin", "\uE71B", () => w.CopyPath(one.Path));
            if (one.IsFolder) menu.Add("Ajouter aux favoris", "\uE734", () => w.AddFavorite(one.Path), enabled: !w.IsFavorite(one.Path));
            menu.Add("Propriétés", "\uE946", () => w.Properties(one.Path), "Alt+Entrée");
        }
        menu.Line();
        Others(menu, c);
    }

    private static void Background(ContextMenu menu, FileMenuContext c)
    {
        var w = c.Window;
        bool real = c.Folder.Length > 0;
        if (real)
        {
            var fresh = menu.Sub("Nouveau", "\uE710");
            fresh.Add("Dossier", "\uE8B7", w.NewFolder, "Ctrl+Maj+N");
            fresh.Items.Add(new Separator());
            fresh.Fill(async () =>
            {
                foreach (var type in await FileApps.NewTypesAsync())
                    fresh.Add(MenuMath.Plain(type.Name), null, () => w.NewFile(type)).Icon = Menus.Picture(type.Icon);
            });
            menu.Add("Coller", "\uE77F", w.Paste, "Ctrl+V", FilesWindow.CanPaste);
            menu.Add("Annuler la dernière action", "\uE7A7", w.Undo, "Ctrl+Z", FileOps.CanUndo);
            menu.Line();
            w.AddViewChoices(menu.Sub("Affichage", "\uE890"));
            w.AddSortChoices(menu.Sub("Trier par", "\uE8CB"));
        }
        menu.Add("Tout sélectionner", "\uE8B3", w.SelectAll, "Ctrl+A");
        menu.Add("Actualiser", "\uE72C", w.Reload, "F5");
        menu.Line();
        if (real)
        {
            menu.Add("Ajouter aux favoris", "\uE734", () => w.AddFavorite(c.Folder), enabled: !w.IsFavorite(c.Folder));
            menu.Add("Copier le chemin", "\uE71B", () => w.CopyPath(c.Folder));
        }
        menu.Add("Ouvrir dans l'Explorateur de Windows", "\uE8A7", () => Files.OpenInWindows(c.Folder));
        if (!real) return;
        menu.Add("Propriétés", "\uE946", () => w.Properties(c.Folder));
        menu.Line();
        Others(menu, c);
    }

    private static void OpenWith(ContextMenu menu, FilesWindow w, FileEntry file)
    {
        var sub = menu.Sub("Ouvrir avec", "\uE7AC");
        sub.Fill(async () =>
        {
            foreach (var app in await FileApps.ForAsync(file.Path))
                sub.Add(MenuMath.Plain(app.Name), app.Icon == null ? "\uE737" : null, () => w.OpenWith(file, app)).Icon ??= Menus.Picture(app.Icon);
            sub.Line();
            sub.Add("Choisir une autre appli…", null, () => w.OpenWith(file, null));
        });
    }

    /// <summary>Le sous-menu « Autres applis », et le menu complet de Windows en bas.</summary>
    private static void Others(ContextMenu menu, FileMenuContext c)
    {
        var sub = menu.Sub("Autres applis", "\uE71D");
        var paths = c.Paths;
        Task<(ShellMenu menu, List<ShellMenuNode> items)?>? reading = null;
        bool closed = false;
        // Après le clic éventuel sur une ligne, qui arrive une fois le menu refermé
        menu.Closed += (_, _) => menu.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => { closed = true; _ = Leave(); });
        async Task Leave() { if (reading != null && await reading is { } r) r.menu.Dispose(); }
        // La lecture prend ~0,4 s (Windows charge les autres applis) : elle commence dès qu'on arrive sur la ligne, avant le sous-menu
        sub.Soon(() => { if (!closed) reading ??= ShellMenu.ReadAsync(c.Folder, paths); });
        sub.Fill(async () =>
        {
            var read = await (reading ??= ShellMenu.ReadAsync(c.Folder, paths));
            if (closed) return;
            // Le sous-menu « Ouvrir avec » n'a pas de nom interne : il se reconnaît à son texte
            var known = new[] { T("Ouvrir avec"), "Ouvrir avec", "Open with" };
            var others = MenuMath.Others(read?.items ?? new(), n => n.Sub != null && known.Contains(MenuMath.Label(n.Text).text.Replace("_", "").TrimEnd('.', '…'), StringComparer.CurrentCultureIgnoreCase));
            Put(sub, others, id => read?.menu.Run(id));
            if (read == null) sub.Items.Add(new MenuItem { Header = T("Windows ne répond pas."), IsEnabled = false });
            sub.Line();
            sub.Add("Menu complet de Windows", "\uE712", () => ShellMenu.Show(c.Folder, paths), paths.Count > 0 ? "Maj+clic droit" : null);
        });
    }

    private static void Put(ItemsControl into, List<ShellMenuNode> nodes, Action<int> run)
    {
        foreach (var n in nodes)
        {
            if (n.Line) { into.Line(); continue; }
            var m = new MenuItem { Header = MenuMath.Label(n.Text).text, IsEnabled = n.Enabled, IsChecked = n.Checked };
            if (n.Pixels != null)
            {
                var image = System.Windows.Media.Imaging.BitmapSource.Create(n.W, n.H, 96, 96, System.Windows.Media.PixelFormats.Pbgra32, null, n.Pixels, n.W * 4);
                image.Freeze();
                m.Icon = Menus.Picture(image);
            }
            if (n.Sub != null) Put(m, n.Sub, run);
            else { int id = n.Id; m.Click += (_, _) => run(id); }
            into.Items.Add(m);
        }
    }
}
