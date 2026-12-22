using System.Windows.Controls;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>Ce sur quoi porte le clic droit : le dossier montré et les éléments choisis (aucun : clic dans le vide).</summary>
/// <param name="Folder">Le dossier ouvert (« » sur l'accueil).</param>
public sealed record FileMenuContext(FilesWindow Window, string Folder, IReadOnlyList<FileEntry> Items)
{
    public FileEntry? One => Items.Count == 1 ? Items[0] : null;
    public bool HasPlaces => Items.Any(i => i.IsPlace);
}

/// <summary>
/// Le menu du clic droit de l'explorateur : simple, en attendant les vrais menus (tâche 8 de la feuille de route).
/// <para><b>Point d'accroche.</b> Remplacer <see cref="Build"/> suffit : l'explorateur lui donne le contexte et ouvre le menu
/// rendu. <see cref="Standard"/> reste disponible pour repartir du menu simple et l'enrichir. Toutes les actions sont des
/// méthodes publiques de <see cref="FilesWindow"/> (<c>Copy</c>, <c>Paste</c>, <c>Trash</c>…).</para>
/// </summary>
public static class FileMenu
{
    public static Func<FileMenuContext, ContextMenu> Build { get; set; } = Standard;

    public static ContextMenu Standard(FileMenuContext c)
    {
        var menu = new ContextMenu();
        var w = c.Window;
        void Add(string text, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = T(text), IsEnabled = enabled };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        void Line() { if (menu.Items.Count > 0 && menu.Items[^1] is not Separator) menu.Items.Add(new Separator()); }

        if (c.Items.Count == 0)
        {
            bool real = c.Folder.Length > 0;
            Add("Nouveau dossier", w.NewFolder, real);
            Add("Coller", w.Paste, real && FilesWindow.CanPaste);
            Line();
            Add("Tout sélectionner", w.SelectAll);
            Add("Actualiser", w.Reload);
            Line();
            if (real) Add("Ajouter aux favoris", () => w.AddFavorite(c.Folder), !w.IsFavorite(c.Folder));
            Add("Ouvrir dans l'Explorateur de Windows", () => Files.OpenInWindows(c.Folder));
            if (real) Add("Propriétés", () => w.Properties(c.Folder));
            return menu;
        }

        Add("Ouvrir", w.OpenSelection);
        if (c.One is { } one)
        {
            if (one.IsFolder) { Add("Ouvrir dans un nouvel onglet", () => w.OpenTab(one.Path)); Add("Ouvrir dans une nouvelle fenêtre", () => Files.Open(one.Path, newWindow: true)); }
            else { Add("Ouvrir avec…", () => w.OpenWith(one.Path)); Add("Aperçu", w.Look); }
            if (w.IsSearching) Add("Ouvrir l'emplacement du fichier", () => Files.Reveal(one.Path));
        }
        Line();
        if (!c.HasPlaces)
        {
            Add("Couper", w.Cut);
            Add("Copier", w.Copy);
            Line();
            if (c.One != null) Add("Renommer", w.Rename);
            Add("Mettre à la corbeille", w.Trash);
            Line();
        }
        if (c.One is { } it)
        {
            Add("Copier le chemin", () => w.CopyPath(it.Path));
            if (it.IsFolder) Add("Ajouter aux favoris", () => w.AddFavorite(it.Path), !w.IsFavorite(it.Path));
            Add("Propriétés", () => w.Properties(it.Path));
        }
        if (menu.Items[^1] is Separator s) menu.Items.Remove(s);
        return menu;
    }
}
