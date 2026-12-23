using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>La colonne de gauche (favoris, disques) et le panneau d'aperçu à droite.</summary>
public sealed partial class FilesWindow
{
    // ------------------------------------------------------------ favoris et disques

    private readonly StackPanel _places = new() { Margin = new Thickness(8, 4, 8, 12) };
    private readonly List<(Button row, string path)> _rows = new();
    private Border? _dropFavorite;
    private int _sideVersion;
    /// <summary>Les disques montrés, et comment mettre à jour leur jauge et leur place libre.</summary>
    private readonly List<(FileEntry drive, Action<FileEntry> show)> _drives = new();
    private readonly DispatcherTimer _spaceSoon = new() { Interval = TimeSpan.FromSeconds(1) };

    private UIElement BuildSide() => new ScrollViewer { Content = _places, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };

    private async void RefreshSide()
    {
        int version = ++_sideVersion;
        var tokens = Options.Favorites?.ToList();
        var (favorites, drives) = await Task.Run(() => (FileReader.Favorites(tokens), FileReader.Drives()));
        if (version != _sideVersion || _leaving) return;
        _places.Children.Clear();
        _rows.Clear();
        _drives.Clear();
        Row(new FileEntry { Label = T("Accueil"), IsFolder = true, IsPlace = true }, null, "\uE80F");
        Head("Favoris");
        foreach (var f in favorites) Row(new FileEntry { Path = f.Path, Name = f.Path, Label = f.Name, IsFolder = true, IsPlace = true }, f.Token);
        _places.Children.Add(_dropFavorite = BuildDropFavorite());
        Head("Disques");
        foreach (var d in drives) Row(d, null);
        LightSide();
    }

    /// <summary>La place libre a pu changer (fichiers copiés, supprimés, fenêtre qui revient) : relue une fois, un instant après.</summary>
    private void SpaceSoon()
    {
        if (_spaceSoon.IsEnabled || _leaving) return;
        _spaceSoon.Tick -= OnSpace;
        _spaceSoon.Tick += OnSpace;
        _spaceSoon.Start();
    }

    private async void OnSpace(object? s, EventArgs e)
    {
        _spaceSoon.Stop();
        int version = _sideVersion;
        var now = await Task.Run(FileReader.Drives);
        if (version != _sideVersion || _leaving) return;
        if (!now.Select(d => d.Label).SequenceEqual(_drives.Select(d => d.drive.Label))) { RefreshSide(); return; }
        bool changed = false;
        for (int i = 0; i < now.Count; i++)
        {
            if (now[i].Detail == _drives[i].drive.Detail) continue;
            changed = true;
            if (now[i].Used == null || _drives[i].drive.Used == null) { RefreshSide(); break; }
            _drives[i].show(now[i]);
            _drives[i] = (now[i], _drives[i].show);
        }
        if (changed && _tab.Path.Length == 0) ReadSoon();
    }

    private void Head(string text) => _places.Children.Add(new TextBlock { Text = T(text), FontSize = 11, FontWeight = FontWeights.SemiBold, Opacity = 0.5, Margin = new Thickness(10, 14, 0, 4) });

    private void Row(FileEntry e, string? favorite, string? glyph = null)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        UIElement icon;
        if (glyph != null) icon = Glyph(glyph, 15);
        else
        {
            var img = new Image { Width = 18, Height = 18 };
            icon = img;
            _ = Fill();
            async Task Fill() { img.Source = await FileThumbs.Large(e, 32); }
        }
        ((FrameworkElement)icon).HorizontalAlignment = HorizontalAlignment.Left;
        ((FrameworkElement)icon).VerticalAlignment = VerticalAlignment.Center;
        line.Children.Add(icon);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(new TextBlock { Text = e.Label, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis });
        Action<FileEntry> show = _ => { };
        if (e.Used != null)
        {
            // Jauge de place occupée
            var bar = new Grid { Height = 4, Margin = new Thickness(0, 4, 4, 0) };
            ColumnDefinition busy = new(), free = new();
            bar.ColumnDefinitions.Add(busy); bar.ColumnDefinitions.Add(free);
            var track = new Border { CornerRadius = new CornerRadius(2) }; track.SetResourceReference(Border.BackgroundProperty, "Pressed"); Grid.SetColumnSpan(track, 2);
            var full = new Border { CornerRadius = new CornerRadius(2) };
            bar.Children.Add(track); bar.Children.Add(full);
            texts.Children.Add(bar);
            var space = new TextBlock { FontSize = 11, Opacity = 0.65, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            texts.Children.Add(space);
            show = d =>
            {
                double used = d.Used ?? 0;
                busy.Width = new GridLength(Math.Max(0.02, used), GridUnitType.Star);
                free.Width = new GridLength(Math.Max(0, 1 - used), GridUnitType.Star);
                if (used > 0.9) full.Background = Ui.B("#F26D6D"); else full.SetResourceReference(Border.BackgroundProperty, "Accent");
                space.Text = d.Detail ?? "";
            };
            show(e);
        }
        Grid.SetColumn(texts, 1);
        line.Children.Add(texts);
        var b = new Button
        {
            Style = (Style)FindResource("Flat"), Content = line, Padding = new Thickness(10, 0, 6, 0), MinHeight = 34, Cursor = Cursors.Arrow, AllowDrop = true, Margin = new Thickness(0, 0, 0, 1),
            ToolTip = e.Path.Length > 0 ? e.Path : null,
        };
        if (e.Used != null) b.Padding = new Thickness(10, 6, 6, 7);
        if (e.IsPlace && e.Path.Length > 0 && favorite == null) _drives.Add((e, show));
        line.Width = SideWidth - 32;
        System.Windows.Automation.AutomationProperties.SetName(b, e.Label);
        b.Click += (_, _) => Navigate(e.Path);
        b.PreviewMouseDown += (_, m) => { if (m.ChangedButton == MouseButton.Middle) { OpenTab(e.Path); m.Handled = true; } };
        b.MouseRightButtonUp += (_, m) =>
        {
            m.Handled = true;
            var menu = new ContextMenu();
            menu.Add("Ouvrir dans un nouvel onglet", "\uE7C3", () => OpenTab(e.Path));
            menu.Add("Ouvrir dans une nouvelle fenêtre", "\uE78B", () => Files.Open(e.Path, newWindow: true));
            if (favorite != null)
            {
                menu.Line();
                menu.Add("Monter", "\uE70E", () => MoveFavorite(favorite, -1));
                menu.Add("Descendre", "\uE70D", () => MoveFavorite(favorite, 1));
                menu.Add("Retirer des favoris", "\uE8D9", () => RemoveFavorite(favorite));
            }
            if (e.Path.Length > 0) { menu.Line(); menu.Add("Propriétés", "\uE946", () => Properties(e.Path)); }
            menu.IsOpen = true;
        };
        if (e.Path.Length > 0) DropOn(b, () => e.Path);
        _rows.Add((b, e.Path));
        _places.Children.Add(b);
    }

    /// <summary>Le favori ou le disque où l'on est.</summary>
    private void LightSide()
    {
        foreach (var (row, path) in _rows)
        {
            bool on = path.Length == 0 ? _tab.Path.Length == 0 : _tab.Path.Length > 0 && FileRules.Same(path, _tab.Path);
            if (on) row.SetResourceReference(BackgroundProperty, "AccentHover"); else row.Background = Brushes.Transparent;
        }
    }

    public bool IsFavorite(string path) => FileReader.Favorites(Options.Favorites).Any(f => FileRules.Same(f.Path, path));

    private void ChangeFavorites(Action<List<string>> change)
    {
        var list = (Options.Favorites ?? FilesSettings.DefaultFavorites.ToList()).ToList();
        change(list);
        Options.Favorites = list;
        App.Current.Settings.Save();
        foreach (var w in Files.Windows) { w.RefreshSide(); if (w.Folder.Length == 0) w.Reload(); }
    }

    public void AddFavorite(string path) { if (!IsFavorite(path)) ChangeFavorites(l => l.Add(FileRules.Clean(path))); }
    private void RemoveFavorite(string token) => ChangeFavorites(l => l.Remove(token));
    private void MoveFavorite(string token, int by) => ChangeFavorites(l =>
    {
        int i = l.IndexOf(token);
        if (i < 0 || i + by < 0 || i + by >= l.Count) return;
        (l[i], l[i + by]) = (l[i + by], l[i]);
    });

    /// <summary>« Déposer ici pour ajouter aux favoris » : visible seulement pendant qu'on glisse un dossier.</summary>
    private Border BuildDropFavorite()
    {
        var b = new Border
        {
            Height = 34, AllowDrop = true, BorderThickness = new Thickness(1), Visibility = Visibility.Collapsed, Background = Brushes.Transparent, Margin = new Thickness(2),
            Child = new TextBlock { Text = T("＋ Ajouter aux favoris"), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        b.SetResourceReference(Border.BorderBrushProperty, "Accent");
        b.SetResourceReference(Border.CornerRadiusProperty, "FlatRadius");
        b.DragOver += (_, e) => { e.Effects = DragDropEffects.Link & e.AllowedEffects; if (e.Effects == 0) e.Effects = DragDropEffects.Copy & e.AllowedEffects; e.Handled = true; };
        b.DragEnter += (_, _) => b.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
        b.DragLeave += (_, _) => b.Background = Brushes.Transparent;
        b.Drop += (_, e) =>
        {
            e.Handled = true;
            e.Effects = DragDropEffects.None; // rien n'est déplacé
            foreach (var p in Dropped(e.Data).Where(Directory.Exists)) AddFavorite(p);
        };
        return b;
    }

    // ------------------------------------------------------------ aperçu

    private readonly StackPanel _preview = new() { Margin = new Thickness(16, 8, 16, 16) };
    private readonly DispatcherTimer _previewSoon = new() { Interval = TimeSpan.FromMilliseconds(130) };
    private bool _previewShown;
    private int _previewVersion;

    private UIElement BuildPreview()
    {
        _previewSoon.Tick += (_, _) => { _previewSoon.Stop(); ShowPreview(); };
        return new ScrollViewer { Content = _preview, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private void TogglePreview()
    {
        Options.Preview = !Options.Preview;
        App.Current.Settings.Save();
        if (Options.Preview && ActualWidth < 860) Say(T("Agrandis la fenêtre pour voir le panneau d'aperçu."));
        FitColumns();
    }

    private void PreviewSoon() { if (!_previewShown) return; _previewSoon.Stop(); _previewSoon.Start(); }

    private async void ShowPreview()
    {
        int version = ++_previewVersion;
        _preview.Children.Clear();
        if (!_previewShown) return;
        var chosen = _view.Selection.Selected();
        if (chosen.Count == 0)
        {
            _preview.Children.Add(new TextBlock { Text = T("Choisis un fichier pour voir son aperçu."), Opacity = 0.5, FontSize = 13, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 60, 0, 0) });
            return;
        }
        if (chosen.Count > 1)
        {
            _preview.Children.Add(Ui.Title(T("{0} choisis", chosen.Count)));
            if (chosen.Any(c => !c.IsFolder)) Fact("Taille des fichiers", FileRules.SizeText(chosen.Where(c => !c.IsFolder).Sum(c => c.Size)));
            return;
        }
        var e = chosen[0];
        var image = new Image { MaxHeight = 220, MaxWidth = PreviewWidth - 32, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        _preview.Children.Add(new Border { Child = image, Height = 230, Margin = new Thickness(0, 0, 0, 12) });
        _preview.Children.Add(new TextBlock { Text = e.Label, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        if (!e.IsPlace) Fact("Type", FileView.TypeOf(e));
        if (!e.IsFolder) Fact("Taille", FileRules.SizeText(e.Size));
        if (e.Detail != null && e.IsPlace) Fact("Place", e.Detail);
        if (e.Modified.Year > 1990) Fact("Modifié", FileRules.DateText(e.Modified, DateTime.Now));
        if (e.IsOnline) Fact("Dans le nuage", T("Pas encore téléchargé sur ce PC."));
        double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        if (e.InZip) { e = await Zips.ForPreview(e); if (version != _previewVersion) return; }
        if (FileRules.IsText(e.Ext) && !e.IsOnline)
        {
            string text = await Task.Run(() => TextStart(e.Path, 1500));
            if (version != _previewVersion) return;
            if (text.Length > 0)
            {
                var block = new TextBlock { Text = text, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 10, TextWrapping = TextWrapping.Wrap, Opacity = 0.85 };
                ((Border)_preview.Children[0]).Child = new Border { Child = block, Padding = new Thickness(10), ClipToBounds = true, CornerRadius = new CornerRadius(6), Background = (Brush)FindResource("Hover") };
                return;
            }
        }
        var img = await FileThumbs.Large(e, (int)(240 * dpi));
        if (version != _previewVersion) return;
        image.Source = img;
        Motion.Run(image, OpacityProperty, Motion.FadeFast, 1, from: 0);
    }

    private void Fact(string name, string value)
    {
        _preview.Children.Add(new TextBlock { Text = T(name), FontSize = 11, Opacity = 0.5, Margin = new Thickness(0, 4, 0, 0) });
        _preview.Children.Add(new TextBlock { Text = value, FontSize = 13, TextWrapping = TextWrapping.Wrap });
    }

    /// <summary>Le début d'un fichier texte (jamais tout : un journal peut peser des gigaoctets).</summary>
    internal static string TextStart(string path, int chars)
    {
        try
        {
            using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(s, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[chars];
            int n = r.ReadBlock(buffer, 0, chars);
            var text = new string(buffer, 0, n);
            return text.Contains('\0') ? "" : text; // pas du texte, malgré son nom
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }
}
