using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Nacre.Native;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>Un onglet : son chemin, ce qu'il a lu, et où on en était.</summary>
internal sealed class FileTab
{
    public readonly FileHistory History = new();
    public string Path => History.Current;
    /// <summary>Tout ce que contient le dossier (avant la recherche), rangé dans l'ordre noté par <see cref="Order"/>.</summary>
    public List<FileEntry> All = new();
    public (string? by, bool desc) Order;
    public string? Problem;
    public string Query = "";
    /// <summary>La recherche regarde aussi dans les sous-dossiers.</summary>
    public bool Deep;
    public bool Searching;
    public List<FileEntry> Found = new();
    public CancellationTokenSource? Stop;
    public double Offset;
    public int Version;
    public bool Loaded;
    /// <summary>À sélectionner dès que c'est lu.</summary>
    public IReadOnlyList<string>? Select;
    public string Title => FileReader.NameOf(Path);
}

/// <summary>Onglets, navigation, lecture des dossiers et recherche.</summary>
public sealed partial class FilesWindow
{
    private readonly List<FileTab> _tabs = new();
    private FileTab _tab = null!;
    private uint _folderWatch;
    private readonly DispatcherTimer _readSoon = new() { Interval = TimeSpan.FromMilliseconds(120) };

    public string Folder => _tab.Path;
    public bool IsSearching => _tab.Deep;

    // ------------------------------------------------------------ onglets

    public void OpenTab(string path, IReadOnlyList<string>? select = null)
    {
        // Une fenêtre restée sur l'accueil sans rien faire : elle sert, au lieu d'ajouter un onglet
        if (path.Length > 0 && _tabs.Count == 1 && _tab.Path.Length == 0 && !_tab.History.CanBack && _tab.Query.Length == 0) { Navigate(path, select); return; }
        Leave();
        var t = new FileTab();
        _tabs.Insert(_tabs.IndexOf(_tab) + 1, t);
        _tab = t;
        Navigate(path, select);
    }

    private void Leave() { _tab.Offset = _view.Offset; EndRename(false); }

    private void Pick(FileTab t)
    {
        if (t == _tab) return;
        Leave();
        _tab = t;
        ShowPlace(0);
        Present(false, t.Offset);
        Read(); // pendant qu'il était derrière, personne ne le surveillait
    }

    /// <summary>Choisit ces fichiers, tout de suite ou dès que le dossier est lu.</summary>
    internal void Pick(IReadOnlyList<string> files) { if (_tab.Loaded) _view.SelectNames(files); else _tab.Select = files; }

    private void CloseTab(FileTab t)
    {
        if (_tabs.Count == 1) { WindowTracker.Close(_hwnd); return; }
        int i = _tabs.IndexOf(t);
        t.Stop?.Cancel();
        if (t == _tab) Pick(_tabs[i + 1 < _tabs.Count ? i + 1 : i - 1]);
        _tabs.Remove(t);
        ShowTabs();
    }

    private void ShowTabs()
    {
        _tabRow.Children.Clear();
        foreach (var t in _tabs)
        {
            bool on = t == _tab;
            var name = new TextBlock { Text = t.Title, FontSize = 13, Opacity = on ? 1 : 0.7, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var line = new DockPanel();
            var close = IconButton("\uE711", "Fermer l'onglet", () => CloseTab(t), 9, 24);
            close.Height = 24;
            DockPanel.SetDock(close, Dock.Right);
            line.Children.Add(close);
            line.Children.Add(name);
            var tab = new Border { Child = line, Height = 34, Padding = new Thickness(12, 0, 4, 0), Margin = new Thickness(0, 0, 4, 0), Background = Brushes.Transparent, ToolTip = t.Path.Length > 0 ? t.Path : null, AllowDrop = true };
            tab.SetResourceReference(Border.CornerRadiusProperty, "FlatRadius");
            if (on) tab.SetResourceReference(Border.BackgroundProperty, "Pressed");
            else
            {
                tab.MouseEnter += (_, _) => tab.SetResourceReference(Border.BackgroundProperty, "Hover");
                tab.MouseLeave += (_, _) => tab.Background = Brushes.Transparent;
            }
            tab.MouseLeftButtonDown += (_, e) => { Pick(t); e.Handled = true; };
            tab.MouseDown += (_, e) => { if (e.ChangedButton == MouseButton.Middle) { CloseTab(t); e.Handled = true; } };
            System.Windows.Automation.AutomationProperties.SetName(tab, t.Title);
            // Glisser des fichiers au-dessus d'un onglet l'ouvre, pour les déposer dedans
            tab.DragEnter += (_, _) => Dispatcher.BeginInvoke(DispatcherPriority.Background, () => Pick(t));
            WindowChrome.SetIsHitTestVisibleInChrome(tab, true);
            _tabRow.Children.Add(tab);
        }
        var plus = IconButton("\uE710", "Nouvel onglet", () => OpenTab(""), 11);
        WindowChrome.SetIsHitTestVisibleInChrome(plus, true);
        _tabRow.Children.Add(plus);
        FitTabs();
    }

    private void FitTabs()
    {
        if (_tabRow.Parent is not FrameworkElement row || row.ActualWidth <= 0) return;
        double room = row.ActualWidth - 132 - 68 - 38; // boutons de la fenêtre, marges, « + »
        double w = Math.Clamp(room / Math.Max(1, _tabs.Count) - 4, 44, 190);
        foreach (var b in _tabRow.Children.OfType<Border>()) b.Width = w;
    }

    // ------------------------------------------------------------ navigation

    public void Navigate(string path, IReadOnlyList<string>? select = null)
    {
        path = path.Length == 0 ? "" : FileRules.Clean(path);
        int dir = _tab.Loaded ? 1 : 0;
        if (_tab.Loaded && FileRules.Same(path, _tab.Path) && _tab.Query.Length == 0) dir = 0;
        _tab.History.Go(path);
        Arrive(dir, select);
    }

    private void Back() { if (_tab.History.CanBack) { string from = _tab.Path; _tab.History.Back(); Arrive(-1, From(from)); } }
    private void Forward() { if (_tab.History.CanForward) { _tab.History.Forward(); Arrive(1, null); } }
    private void Up() { if (_tab.Path.Length == 0) return; string from = _tab.Path; _tab.History.Go(FileRules.Parent(from)); Arrive(-1, From(from)); }

    /// <summary>En revenant, le dossier d'où l'on vient est sélectionné.</summary>
    private IReadOnlyList<string>? From(string path) => path.Length > 0 && FileRules.Same(FileRules.Parent(path), _tab.Path) ? new[] { path } : null;

    private int _arriving;

    private void Arrive(int direction, IReadOnlyList<string>? select)
    {
        EndRename(false);
        _tab.Stop?.Cancel();
        (_tab.Query, _tab.Deep, _tab.Searching, _tab.Select, _tab.Problem, _tab.Offset, _tab.Loaded) = ("", false, false, select, null, 0, false);
        _tab.All = new();
        _arriving = direction;
        ShowPlace(direction);
        Read();
    }

    /// <summary>Tout ce qui dit où l'on est : onglets, adresse, boutons, favori allumé, surveillance du dossier.</summary>
    private void ShowPlace(int _)
    {
        Title = _tab.Title;
        ShowTabs();
        ShowCrumbs();
        if (_search.Text != _tab.Query) { _quiet = true; _search.Text = _tab.Query; _quiet = false; }
        void Enable(Button b, bool on) { b.IsEnabled = on; b.Opacity = on ? 1 : 0.35; }
        Enable(_backB, _tab.History.CanBack);
        Enable(_forwardB, _tab.History.CanForward);
        Enable(_upB, _tab.Path.Length > 0);
        Enable(_newB, _tab.Path.Length > 0);
        _inZip = Zips.Contains(_tab.Path);
        _newB.Visibility = !_inZip && ActualWidth >= 760 ? Visibility.Visible : Visibility.Collapsed;
        _extractB.Visibility = _inZip ? Visibility.Visible : Visibility.Collapsed;
        LightSide();
        WatchFolder();
    }

    /// <summary>On regarde l'intérieur d'une archive zip : lire, copier, extraire, mais rien y changer.</summary>
    private bool _inZip;
    private Button _extractB = null!;

    private void WatchFolder()
    {
        if (_hwnd == IntPtr.Zero) return;
        ShellFiles.Unwatch(_folderWatch);
        string path = _tab.Path;
        _folderWatch = path.Length > 0 && !_inZip ? ShellFiles.Watch(_hwnd, FolderChanged, path) : 0;
    }

    // ------------------------------------------------------------ lecture

    private bool _stale;
    private long _readEnd, _readCost;

    /// <summary>
    /// Windows signale un changement : on relit un instant après. Dans une longue rafale (téléchargement, grosse copie), un gros
    /// dossier est relu moins souvent, selon ce que coûte une lecture. Fenêtre réduite : seulement quand elle revient.
    /// </summary>
    private void ReadSoon()
    {
        if (WindowState == WindowState.Minimized) { _stale = true; return; }
        if (_readSoon.IsEnabled) return;
        _readSoon.Interval = TimeSpan.FromMilliseconds(Math.Clamp(_readCost * 30 - (Environment.TickCount64 - _readEnd), 120, 2000));
        _readSoon.Tick -= OnReadSoon;
        _readSoon.Tick += OnReadSoon;
        _readSoon.Start();
    }

    /// <summary>La fenêtre revient : ce qui a changé pendant qu'elle était réduite.</summary>
    private void ReadIfStale() { if (_stale && WindowState != WindowState.Minimized && !_leaving) Read(); }

    private void OnReadSoon(object? s, EventArgs e) { _readSoon.Stop(); Read(); }

    public void Reload() => Read();

    private async void Read()
    {
        var tab = _tab;
        _stale = false;
        int version = ++tab.Version;
        string path = tab.Path;
        bool hidden = Options.ShowHidden;
        var old = tab.All;
        var (_, sort, desc) = Options.ViewOf(path);
        (string? by, bool desc) order = path.Length == 0 ? default : (sort, desc); // l'accueil garde son ordre
        bool sorted = tab.Order == order;
        long start = Environment.TickCount64;
        // Lecture longue (disque réseau, dossier énorme) : on le dit, sans clignoter pour les autres
        var slow = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        slow.Tick += (_, _) => { slow.Stop(); if (tab == _tab && !tab.Loaded) { _view.Show(Array.Empty<FileEntry>(), true, FileSort.Name, false, Options.Icon, Options.Details, false); _view.Say(T("Lecture du dossier…")); } };
        slow.Start();
        FileReader.Content c;
        try
        {
            c = await Task.Run(() =>
            {
                var r = FileReader.Read(path, hidden);
                return r with { Items = FileSort.Renew(old, r.Items, order.by, order.desc, sorted) };
            });
        }
        catch (Exception ex) { App.Log(new InvalidOperationException("Lecture d'un dossier : " + ex.GetType().Name)); c = new FileReader.Content(new(), T("Impossible de lire ce dossier."), false); }
        finally { slow.Stop(); }
        if (version != tab.Version || _leaving) return; // on est déjà ailleurs
        if (c.Gone && tab.Loaded)
        {
            // Le dossier vient d'être supprimé ou débranché : on remonte au premier qui existe encore
            string up = await Task.Run(() => { string p = path; while (p.Length > 0 && !FileReader.Exists(p)) p = FileRules.Parent(p); return p; });
            if (version != tab.Version || _leaving) return;
            tab.History.Go(up);
            if (tab == _tab) { Arrive(-1, null); Say(T("Ce dossier n'existe plus.")); }
            else tab.Loaded = false;
            return;
        }
        bool first = !tab.Loaded, same = !first && c.Items == old && tab.All == old && c.Problem == tab.Problem;
        (_readEnd, _readCost) = (Environment.TickCount64, Environment.TickCount64 - start);
        if (!same) (tab.All, tab.Order, tab.Problem, tab.Loaded) = (c.Items, order, c.Problem, true);
        if (tab != _tab || same && tab.Select == null && _renameWhenRead == null) return; // rien de neuf : rien à redessiner
        if (!same && !first) SpaceSoon();
        MarkCut(tab.All);
        if (tab.Deep && !first) return; // les résultats d'une recherche ne bougent pas tout seuls
        Present(!first, tab.Offset);
        if (tab.Select is { } wanted) { tab.Select = null; _view.SelectNames(wanted); }
        if (_renameWhenRead is { } fresh && tab.All.Any(e => FileRules.Same(e.Path, fresh)))
        {
            _renameWhenRead = null;
            _view.SelectNames(new[] { fresh });
            Rename(); // nouveau dossier : on écrit son nom tout de suite
        }
        if (first) { _view.Arrive(_arriving); _arriving = 0; }
    }

    /// <summary>Montre l'onglet courant : tri, présentation retenue pour ce dossier, recherche.</summary>
    private void Present(bool keepPlace, double offset = 0)
    {
        var (grid, sort, desc) = Options.ViewOf(_tab.Path);
        List<FileEntry> items;
        if (_tab.Deep) items = FileSort.Sort(_tab.Found, sort, desc);
        else
        {
            var words = _tab.Query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (_tab.Path.Length > 0 && _tab.Order != (sort, desc)) (_tab.All, _tab.Order) = (FileSort.Sort(_tab.All, sort, desc), (sort, desc));
            items = _tab.All;
            if (words.Length > 0)
            {
                items = items.ToList();
                foreach (var e in items) e.Selected &= FileRules.Matches(e.Label, words); // jamais une sélection qu'on ne voit pas
                items.RemoveAll(e => !FileRules.Matches(e.Label, words) && !FileRules.Matches(e.Name, words));
            }
        }
        _view.Show(items, grid, sort, desc, Options.Icon, Options.Details, keepPlace, offset);
        _view.Say(items.Count > 0 || !_tab.Loaded && !_tab.Deep ? null
            : _tab.Searching ? null
            : _tab.Problem ?? (_tab.Query.Length == 0 ? T("Ce dossier est vide.") : _tab.Deep ? T("Rien trouvé.") : T("Rien trouvé ici. Appuie sur Entrée pour chercher aussi dans les sous-dossiers.")));
        _modeB.Content = Glyph(grid ? "\uE8FD" : "\uF0E2");
        _modeB.ToolTip = T(grid ? "Afficher en liste" : "Afficher en grille");
        ShowDetailsButton();
        ShowCount();
    }

    // ------------------------------------------------------------ présentation

    /// <summary>« Plus d'infos », pour toutes les fenêtres et tous les dossiers.</summary>
    private void ToggleDetails()
    {
        Options.Details = !Options.Details;
        App.Current.Settings.Save();
        foreach (var w in Files.Windows)
        {
            w.EndRename(false);
            w.Present(true);
        }
        _view.Arrive(0);
    }

    /// <summary>Allumé quand les infos sont montrées.</summary>
    private void ShowDetailsButton()
    {
        if (Options.Details) _detailsB.SetResourceReference(BackgroundProperty, "AccentHover"); else _detailsB.Background = Brushes.Transparent;
        _detailsB.ToolTip = T(Options.Details ? "Cacher les infos des fichiers" : "Plus d'infos sur les fichiers");
    }

    /// <summary>Le nombre d'éléments d'un dossier dépend des fichiers cachés : à recompter.</summary>
    private void ForgetCounts() { foreach (var e in _tabs.SelectMany(t => t.All)) if (e.IsFolder) e.More = null; }

    private void SetView(bool grid) { EndRename(false); Options.Remember(_tab.Path, grid, _view.SortBy, _view.Descending); AfterView(); }
    private void SetSort(string by, bool desc) { EndRename(false); Options.Remember(_tab.Path, _view.IsGrid, by, desc); AfterView(); }
    private void ViewEverywhere()
    {
        Options.UseEverywhere(_view.IsGrid, _view.SortBy, _view.Descending);
        App.Current.Settings.Save();
        foreach (var w in Files.Windows) { w.EndRename(false); w.Present(true); }
        Say(T("Tous les dossiers sont maintenant rangés comme celui-ci."));
    }
    private void SortBy(string by) => SetSort(by, by == _view.SortBy ? !_view.Descending : FileSort.StartsDescending(by));

    private void AfterView()
    {
        App.Current.Settings.Save();
        Present(true);
        _view.Reveal(_view.Selection.Focus);
        _view.Arrive(0);
    }

    private static readonly double[] Sizes = { 48, 64, 96, 128, 176, 240 };

    private void Zoom(int step)
    {
        if (!_view.IsGrid) return;
        int i = Array.FindIndex(Sizes, s => s >= Options.Icon - 1);
        double next = Sizes[Math.Clamp((i < 0 ? 2 : i) + step, 0, Sizes.Length - 1)];
        if (next == Options.Icon) return;
        Options.Icon = next;
        App.Current.Settings.Save();
        Present(true);
    }

    // ------------------------------------------------------------ recherche

    private bool _quiet;

    private void OnQuery()
    {
        if (_quiet) return;
        _tab.Stop?.Cancel();
        _tab.Query = _search.Text.Trim();
        (_tab.Deep, _tab.Searching) = (false, false);
        Present(false);
    }

    /// <summary>Entrée dans la recherche : aussi dans les sous-dossiers.</summary>
    private async void SearchDeep()
    {
        var tab = _tab;
        if (tab.Query.Length == 0 || tab.Path.Length == 0) return;
        tab.Stop?.Cancel();
        var stop = tab.Stop = new CancellationTokenSource();
        (tab.Deep, tab.Searching) = (true, true);
        tab.Found = new();
        Present(false);
        string path = tab.Path, query = tab.Query;
        bool hidden = Options.ShowHidden;
        try
        {
            await Task.Run(() => FileReader.Search(path, query, hidden, pack => Dispatcher.BeginInvoke(() =>
            {
                if (stop.IsCancellationRequested) return;
                tab.Found.AddRange(pack);
                if (tab == _tab) Present(true);
            }), stop.Token));
        }
        catch (Exception ex) { App.Log(new InvalidOperationException("Recherche : " + ex.GetType().Name)); }
        if (stop.IsCancellationRequested) return;
        tab.Searching = false;
        if (tab == _tab) _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, () => { if (tab == _tab && tab.Deep) Present(true); });
    }
}
