using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>« Ajouter un jeu » : on choisit son dossier, puis son .exe.</summary>
public static class AddGameWindow
{
    public static void Open(Window? owner)
    {
        var w = Ui.DarkWindow(owner, "Ajouter un jeu", 560);

        var name = Ui.TextBox();
        var folder = Ui.TextBox();
        folder.IsReadOnly = true;
        var browseFolder = Ui.Button("Choisir le dossier…");
        browseFolder.Margin = new Thickness(8, 0, 0, 0);

        var exes = new ComboBox { FontSize = 13, Padding = new Thickness(6, 5, 6, 5), MinWidth = 380 };
        var browseExe = Ui.Button("Autre .exe…");
        var args = Ui.TextBox();

        var catUnofficial = new RadioButton { Style = (Style)Application.Current.Resources["Chip"], GroupName = "cat", Content = T("Moddé / non officiel"), IsChecked = true };
        var catOther = new RadioButton { Style = (Style)Application.Current.Resources["Chip"], GroupName = "cat", Content = T("Autre jeu") };

        string? coverPath = null;
        var coverLabel = new TextBlock { Text = T("Aucune (trouvée automatiquement si possible)"), FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Foreground = Ink.A(0xB3) };
        var browseCover = Ui.Button("Choisir une image…");
        browseCover.Margin = new Thickness(0, 0, 12, 0);

        var error = new TextBlock { Foreground = Ui.B("#FF8A80"), FontSize = 13, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap };

        void FillExes(string dir, string? select = null)
        {
            var list = ShortcutScanner.FindExes(dir);
            if (select != null && !list.Contains(select)) list.Insert(0, select);
            exes.ItemsSource = list.Select(f => new ComboBoxItem { Content = Path.GetRelativePath(dir, f), Tag = f }).ToList();
            exes.SelectedIndex = select != null ? list.IndexOf(select) : (list.Count > 0 ? 0 : -1);
            if (list.Count == 0) error.Text = T("Aucun .exe trouvé dans ce dossier. Utilise « Autre .exe… ».");
            else error.Text = "";
        }

        browseFolder.Click += (_, _) =>
        {
            var dlg = new OpenFolderDialog { Title = T("Choisis le dossier du jeu") };
            if (Directory.Exists(@"C:\JEUX")) dlg.InitialDirectory = @"C:\JEUX";
            if (dlg.ShowDialog(w) != true) return;
            folder.Text = dlg.FolderName;
            if (string.IsNullOrWhiteSpace(name.Text))
                name.Text = ShortcutScanner.PrettyName(Path.GetFileName(dlg.FolderName), Path.Combine(dlg.FolderName, "x.exe"));
            FillExes(dlg.FolderName);
        };

        browseExe.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Title = T("Choisis l'exécutable du jeu"), Filter = "Programmes|*.exe" };
            if (Directory.Exists(folder.Text)) dlg.InitialDirectory = folder.Text;
            if (dlg.ShowDialog(w) != true) return;
            if (!Directory.Exists(folder.Text) || !dlg.FileName.StartsWith(folder.Text, StringComparison.OrdinalIgnoreCase))
                folder.Text = Path.GetDirectoryName(dlg.FileName)!;
            if (string.IsNullOrWhiteSpace(name.Text))
                name.Text = ShortcutScanner.PrettyName(Path.GetFileNameWithoutExtension(dlg.FileName), dlg.FileName);
            FillExes(folder.Text, dlg.FileName);
        };

        browseCover.Click += (_, _) =>
        {
            var dlg = new OpenFileDialog { Title = T("Choisis une cover (portrait, 600×900 idéalement)"), Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
            if (dlg.ShowDialog(w) != true) return;
            coverPath = dlg.FileName;
            coverLabel.Text = Path.GetFileName(coverPath);
        };

        var add = Ui.Button("Ajouter", primary: true);
        var cancel = Ui.Button("Annuler");
        cancel.Click += (_, _) => w.Close();
        add.Click += (_, _) =>
        {
            var exe = (exes.SelectedItem as ComboBoxItem)?.Tag as string;
            if (string.IsNullOrWhiteSpace(name.Text)) { error.Text = T("Donne un nom au jeu."); return; }
            if (exe == null || !File.Exists(exe)) { error.Text = T("Choisis le dossier du jeu puis son .exe."); return; }

            var game = new ManualGame
            {
                Name = name.Text.Trim(),
                Exe = exe,
                Folder = Directory.Exists(folder.Text) ? folder.Text : Path.GetDirectoryName(exe),
                Arguments = string.IsNullOrWhiteSpace(args.Text) ? null : args.Text.Trim(),
                Category = catOther.IsChecked == true ? "autre" : "nonofficiel",
            };
            var lib = App.Current.Library;
            if (coverPath != null) lib.Settings.CustomCovers[game.Id] = coverPath;
            lib.AddManualGame(game);
            w.Close();
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(folder);
        Grid.SetColumn(browseFolder, 1);
        grid.Children.Add(browseFolder);

        var exeRow = new Grid();
        exeRow.ColumnDefinitions.Add(new ColumnDefinition());
        exeRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        exeRow.Children.Add(exes);
        Grid.SetColumn(browseExe, 1);
        exeRow.Children.Add(browseExe);

        var panel = new StackPanel();
        panel.Children.Add(Ui.Title("Ajouter un jeu"));
        panel.Children.Add(Ui.Label("1. Dossier du jeu"));
        panel.Children.Add(grid);
        panel.Children.Add(Ui.Label("2. Exécutable à lancer"));
        panel.Children.Add(exeRow);
        panel.Children.Add(Ui.Label("Nom affiché"));
        panel.Children.Add(name);
        panel.Children.Add(Ui.Label("Arguments de lancement (facultatif)"));
        panel.Children.Add(args);
        panel.Children.Add(Ui.Label("Catégorie"));
        panel.Children.Add(Ui.Row(catUnofficial, catOther));
        panel.Children.Add(Ui.Label("Cover (facultatif)"));
        panel.Children.Add(Ui.Row(browseCover, coverLabel));
        panel.Children.Add(error);
        panel.Children.Add(Ui.Buttons(cancel, add));

        w.Content = Ui.Frame(panel);
        w.ShowDialog();
    }
}
