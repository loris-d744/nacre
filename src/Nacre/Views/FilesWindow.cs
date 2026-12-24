using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Nacre.Native;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Une fenêtre de l'explorateur : onglets, barre d'adresse, favoris et disques, fichiers, aperçu. C'est une vraie fenêtre de
/// Windows (accrochage, Alt+Tab, dock…), dont Nacre dessine tout l'intérieur. Ce fichier : la fenêtre et sa mise en page.
/// <list type="bullet">
/// <item><c>FilesWindow.Tabs.cs</c> : onglets, lecture des dossiers, recherche.</item>
/// <item><c>FilesWindow.Side.cs</c> : favoris, disques, panneau d'aperçu.</item>
/// <item><c>FilesWindow.Actions.cs</c> : copier, coller, renommer, supprimer, glisser-déposer, clavier.</item>
/// </list>
/// </summary>
public sealed partial class FilesWindow : Window
{
    private const double SideWidth = 212, PreviewWidth = 280;

    private readonly FileView _view = new();
    private readonly Grid _root = new();
    private readonly Border _back = new(), _sideBack = new(), _mainBack = new();
    private readonly StackPanel _tabRow = new() { Orientation = Orientation.Horizontal };
    private readonly ColumnDefinition _sideCol = new() { Width = new GridLength(SideWidth) }, _previewCol = new() { Width = new GridLength(0) };
    private readonly TextBox _search = new();
    private readonly TextBlock _searchHint = new() { Opacity = 0.5, FontSize = 13, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _count = new() { FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _news = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _undo;
    private Button _backB = null!, _forwardB = null!, _upB = null!, _modeB = null!, _previewB = null!, _newB = null!, _maxB = null!, _detailsB = null!;
    private IntPtr _hwnd;
    private uint _driveWatch;

    private static FilesSettings Options => Files.Options;

    public FilesWindow(string path, IReadOnlyList<string>? select = null)
    {
        Title = FileReader.NameOf(path);
        MinWidth = 420; MinHeight = 320;
        Background = Brushes.Transparent;
        Foreground = Ink.A(0xF2);
        SetResourceReference(FontFamilyProperty, "UiFont");
        UseLayoutRounding = true;
        PlaceOnScreen();
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 42, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(-1), CornerRadius = default, UseAeroCaptionButtons = false });

        _undo = SmallButton(T("Annuler l'action"), Undo);
        _undo.Visibility = Visibility.Collapsed;
        BuildLayout();
        HookView();
        _tabs.Add(_tab = new FileTab());
        Navigate(path, select);

        Theme.Changed += OnTheme;
        FileOps.Changed += OnOps;
        StateChanged += (_, _) => { FitMaximized(); ReadIfStale(); };
        SizeChanged += (_, _) => FitColumns();
        Activated += (_, _) => { Files.Used(this); CheckClipboard(); SpaceSoon(); };
        PreviewKeyDown += MenuByKey;
        PreviewKeyUp += MenuByKey;
        PreviewKeyDown += OnKeys;
        PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.XButton1) { Back(); e.Handled = true; }
            if (e.ChangedButton == MouseButton.XButton2) { Forward(); e.Handled = true; }
        };
    }

    // ------------------------------------------------------------ fenêtre

    /// <summary>La taille d'avant, sans dépasser l'écran ; une deuxième fenêtre se décale un peu.</summary>
    private void PlaceOnScreen()
    {
        var area = SystemParameters.WorkArea;
        double w = Options.Width > 0 ? Options.Width : Math.Min(1120, area.Width * 0.8), h = Options.Height > 0 ? Options.Height : Math.Min(720, area.Height * 0.8);
        Width = Math.Clamp(w, MinWidth, Math.Max(MinWidth, area.Width - 40));
        Height = Math.Clamp(h, MinHeight, Math.Max(MinHeight, area.Height - 40));
        WindowStartupLocation = WindowStartupLocation.Manual;
        double shift = Files.Windows.Count % 6 * 30;
        Left = Math.Min(area.Left + (area.Width - Width) / 2 + shift, area.Right - Width);
        Top = Math.Min(area.Top + (area.Height - Height) / 2 + shift, area.Bottom - Height);
        if (Options.Maximized) WindowState = WindowState.Maximized;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;
        var src = HwndSource.FromHwnd(_hwnd);
        src.CompositionTarget.BackgroundColor = Colors.Transparent; // laisse voir le flou de Windows
        src.AddHook(Hook);
        HideCaptionButtons(_hwnd);
        Files.Opened(this);
        WindowAnimations.Born(_hwnd);
        ContentRendered += (_, _) => WindowAnimations.Drawn(_hwnd);
        OnTheme();
        FitMaximized();
        _driveWatch = ShellFiles.Watch(_hwnd, DrivesChanged, null);
        WatchFolder();
        RefreshSide();
    }

    /// <summary>Le cadre de verre laisse voir les boutons de Windows (réduire, agrandir, fermer) derrière les nôtres : on les enlève.</summary>
    internal static void HideCaptionButtons(IntPtr h) =>
        Native.NativeMethods.SetWindowLongPtr(h, -16 /* GWL_STYLE */, new IntPtr(Native.NativeMethods.GetWindowLongPtr(h, -16).ToInt64() & ~0x00080000L /* WS_SYSMENU */));

    /// <summary>Le fond et les coins de l'ambiance. Le flou est celui de Windows (rien à redessiner par Nacre).</summary>
    private void OnTheme()
    {
        var c = ((SolidColorBrush)FindResource("PanelBack")).Color;
        bool clear = Theme.Current.Clarity > 0 && SystemParameters.IsGlassEnabled;
        _sideBack.Background = new SolidColorBrush(Color.FromArgb(clear ? (byte)0xB0 : (byte)0xFF, c.R, c.G, c.B));
        _mainBack.Background = new SolidColorBrush(Color.FromArgb(clear ? (byte)0xE0 : (byte)0xFF, c.R, c.G, c.B));
        if (_hwnd == IntPtr.Zero) return;
        int dark = Ink.Light ? 0 : 1;
        DwmSetWindowAttribute(_hwnd, 20 /* DWMWA_USE_IMMERSIVE_DARK_MODE */, ref dark, sizeof(int));
        int backdrop = clear ? 3 /* acrylique */ : 1, corner = WindowFrames.CornerOf(Theme.Current.Roundness);
        DwmSetWindowAttribute(_hwnd, 38 /* DWMWA_SYSTEMBACKDROP_TYPE */, ref backdrop, sizeof(int));
        DwmSetWindowAttribute(_hwnd, 33 /* DWMWA_WINDOW_CORNER_PREFERENCE */, ref corner, sizeof(int));
    }

    /// <summary>Agrandie, une fenêtre de Windows dépasse de l'écran de l'épaisseur de son cadre : le contenu s'en écarte.</summary>
    private void FitMaximized()
    {
        bool max = WindowState == WindowState.Maximized;
        double k = VisualTreeHelper.GetDpi(this).DpiScaleX;
        _root.Margin = new Thickness(max ? (GetSystemMetrics(32 /* SM_CXSIZEFRAME */) + GetSystemMetrics(92 /* SM_CXPADDEDBORDER */)) / k : 0);
        if (_maxB != null) { _maxB.Content = Glyph(max ? "\uE923" : "\uE922", 10); _maxB.ToolTip = T(max ? "Restaurer" : "Agrandir"); }
    }

    /// <summary>Fenêtre étroite : l'aperçu, puis les favoris laissent leur place aux fichiers.</summary>
    private void FitColumns()
    {
        _sideCol.Width = new GridLength(ActualWidth < 640 ? 0 : SideWidth);
        bool preview = Options.Preview && ActualWidth >= 860;
        _previewCol.Width = new GridLength(preview ? PreviewWidth : 0);
        if (preview != _previewShown) { _previewShown = preview; ShowPreview(); }
    }

    /// <summary>Ouverte sur le bureau virtuel où l'on est (Windows voile celles des autres).</summary>
    internal bool IsHere => _hwnd != IntPtr.Zero && !_leaving && (DwmGetWindowAttribute(_hwnd, DWMWA_CLOAKED, out int c, sizeof(int)) != 0 || c == 0);

    internal void BringUp()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        WindowOrder.Activate(_hwnd);
        _view.Focus();
    }

    private const uint FolderChanged = 0x8000 + 71, DrivesChanged = 0x8000 + 72; // WM_APP + …

    private IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == FolderChanged || msg == DrivesChanged)
        {
            ShellFiles.Release(wParam, lParam);
            if (msg == FolderChanged) ReadSoon(); else { RefreshSide(); if (_tab.Path.Length == 0) ReadSoon(); }
            handled = true;
        }
        return IntPtr.Zero;
    }

    private bool _leaving;

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        _leaving = true;
        _quick?.Close();
        if (WindowState != WindowState.Minimized)
        {
            Options.Maximized = WindowState == WindowState.Maximized;
            if (RestoreBounds is { IsEmpty: false } r) (Options.Width, Options.Height) = (r.Width, r.Height);
            App.Current.Settings.Save();
        }
        // Une copie est en cours : sa fenêtre d'avancement dépend de celle-ci. On se cache, et on part quand elle est finie.
        if (_working == 0) return;
        e.Cancel = true;
        WindowTracker.SetOwn(_hwnd, false);
        Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        Theme.Changed -= OnTheme;
        FileOps.Changed -= OnOps;
        ShellFiles.Unwatch(_driveWatch);
        ShellFiles.Unwatch(_folderWatch);
        _readSoon.Stop(); _previewSoon.Stop(); _spaceSoon.Stop(); _newsGone.Stop();
        foreach (var t in _tabs) t.Stop?.Cancel();
        Files.Closed(this, _hwnd);
    }

    // ------------------------------------------------------------ mise en page

    private static TextBlock Glyph(string g, double size = 14) => new() { Text = g, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = size };

    private static Button IconButton(string glyph, string tip, Action act, double size = 14, double width = 34)
    {
        var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = Glyph(glyph, size), Width = width, Height = 32, ToolTip = T(tip), Cursor = Cursors.Arrow };
        System.Windows.Automation.AutomationProperties.SetName(b, T(tip));
        b.Click += (_, _) => act();
        return b;
    }

    private static Button SmallButton(string text, Action act)
    {
        var b = new Button { Style = (Style)Application.Current.Resources["Flat"], Content = new TextBlock { Text = text, FontSize = 12 }, Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(8, 0, 0, 0) };
        b.SetResourceReference(BackgroundProperty, "AccentSoft");
        b.Click += (_, _) => act();
        return b;
    }

    private void BuildLayout()
    {
        _root.ColumnDefinitions.Add(_sideCol);
        _root.ColumnDefinitions.Add(new ColumnDefinition());
        _root.ColumnDefinitions.Add(_previewCol);
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
        _root.RowDefinitions.Add(new RowDefinition());
        _root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(32) });
        void Put(UIElement e, int row, int col, int rows = 1, int cols = 1)
        {
            Grid.SetRow(e, row); Grid.SetColumn(e, col); Grid.SetRowSpan(e, rows); Grid.SetColumnSpan(e, cols);
            _root.Children.Add(e);
        }
        Put(_sideBack, 0, 0, 4, 3);
        Put(_mainBack, 1, 1, 3, 2);
        Put(BuildTabs(), 0, 0, 1, 3);
        Put(BuildSide(), 1, 0, 3);
        Put(BuildBar(), 1, 1, 1, 2);
        Put(_view, 2, 1);
        Put(BuildPreview(), 2, 2);
        Put(BuildStatus(), 3, 1, 1, 2);
        Content = _root;
    }

    /// <summary>La rangée du haut : onglets, vide pour déplacer la fenêtre, et ses trois boutons.</summary>
    private UIElement BuildTabs()
    {
        var row = new DockPanel { LastChildFill = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top };
        buttons.Children.Add(IconButton("\uE921", "Réduire la fenêtre", () => SystemCommands.MinimizeWindow(this), 10, 44));
        buttons.Children.Add(_maxB = IconButton("\uE922", "Agrandir", () => { if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this); else SystemCommands.MaximizeWindow(this); }, 10, 44));
        buttons.Children.Add(IconButton("\uE8BB", "Fermer", () => WindowTracker.Close(_hwnd), 10, 44));
        DockPanel.SetDock(buttons, Dock.Right);
        row.Children.Add(buttons);
        _tabRow.HorizontalAlignment = HorizontalAlignment.Left;
        _tabRow.VerticalAlignment = VerticalAlignment.Center;
        _tabRow.Margin = new Thickness(8, 2, 60, 0); // toujours de quoi attraper la fenêtre
        row.SizeChanged += (_, _) => FitTabs();
        row.Children.Add(_tabRow);
        foreach (Button b in buttons.Children) WindowChrome.SetIsHitTestVisibleInChrome(b, true);
        return row;
    }

    private UIElement BuildBar()
    {
        var bar = new DockPanel { Margin = new Thickness(8, 6, 8, 6) };
        void Left(UIElement e) { DockPanel.SetDock(e, Dock.Left); bar.Children.Add(e); }
        void Right(UIElement e) { DockPanel.SetDock(e, Dock.Right); bar.Children.Add(e); }
        Left(_backB = IconButton("\uE72B", "Dossier précédent", Back));
        Left(_forwardB = IconButton("\uE72A", "Dossier suivant", Forward));
        Left(_upB = IconButton("\uE74A", "Dossier au-dessus", Up));
        Right(IconButton("\uE712", "Plus", ShowMore));
        Right(_previewB = IconButton("\uE8A0", "Panneau d'aperçu", TogglePreview));
        var sort = IconButton("\uE8CB", "Trier", ShowSort);
        Right(sort);
        Right(_modeB = IconButton("\uE8FD", "Liste", () => SetView(!_view.IsGrid)));
        // Avec son nom écrit : une option qu'on doit voir sans la chercher
        _detailsB = IconButton("\uE946", "Plus d'infos sur les fichiers", ToggleDetails);
        var infos = new TextBlock { Text = T("Plus d'infos"), FontSize = 13, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var both = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 0) };
        var info = Glyph("\uE946"); info.VerticalAlignment = VerticalAlignment.Center;
        both.Children.Add(info); both.Children.Add(infos);
        (_detailsB.Content, _detailsB.Width, _detailsB.Margin) = (both, double.NaN, new Thickness(2, 0, 2, 0));
        Right(_detailsB);
        Right(_newB = IconButton("\uE8F4", "Nouveau dossier", NewFolder));
        _extractB = IconButton("\uE8B7", "Sortir tous les fichiers du zip, dans un nouveau dossier à côté", ExtractAll);
        _extractB.Content = new TextBlock { Text = T("Tout extraire"), FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(12, 0, 12, 0) };
        (_extractB.Width, _extractB.Margin, _extractB.Visibility) = (double.NaN, new Thickness(2, 0, 6, 0), Visibility.Collapsed);
        _extractB.SetResourceReference(BackgroundProperty, "AccentSoft");
        Right(_extractB);

        // Recherche
        _search.Style = (Style)FindResource("SearchBox");
        _search.FontSize = 13;
        _searchHint.Text = T("Rechercher");
        var find = new Grid { Width = 180 };
        var box = Field(find);
        var glass = Glyph("\uE721", 12); glass.Opacity = 0.6; glass.VerticalAlignment = VerticalAlignment.Center; glass.HorizontalAlignment = HorizontalAlignment.Left;
        _search.Margin = new Thickness(22, 0, 0, 0); _searchHint.Margin = new Thickness(24, 0, 0, 0);
        find.Children.Add(glass); find.Children.Add(_searchHint); find.Children.Add(_search);
        System.Windows.Automation.AutomationProperties.SetName(_search, T("Rechercher"));
        _search.TextChanged += (_, _) => { _searchHint.Visibility = _search.Text.Length > 0 ? Visibility.Collapsed : Visibility.Visible; OnQuery(); };
        box.Margin = new Thickness(6, 0, 6, 0);
        Right(box);
        SizeChanged += (_, _) =>
        {
            find.Width = ActualWidth < 760 ? 110 : 180;
            infos.Visibility = ActualWidth < 860 ? Visibility.Collapsed : Visibility.Visible;
            // Étroite : l'adresse d'abord (ces boutons restent au clic droit, au clavier et dans les colonnes de la liste)
            static Visibility From(bool on) => on ? Visibility.Visible : Visibility.Collapsed;
            _newB.Visibility = From(ActualWidth >= 760 && !_inZip);
            _previewB.Visibility = From(ActualWidth >= 860); // en dessous, il n'y a pas de place pour ce panneau
            sort.Visibility = _detailsB.Visibility = From(ActualWidth >= 560);
        };

        bar.Children.Add(BuildAddress());
        return bar;
    }

    /// <summary>Un champ arrondi (adresse, recherche).</summary>
    private static Border Field(UIElement content)
    {
        var b = new Border { Child = content, Padding = new Thickness(10, 0, 8, 0), BorderThickness = new Thickness(1), Height = 32 };
        b.SetResourceReference(Border.BackgroundProperty, "Hover");
        b.SetResourceReference(Border.BorderBrushProperty, "GlassBorder");
        b.SetResourceReference(Border.CornerRadiusProperty, "FlatRadius");
        return b;
    }

    // --- Adresse : des morceaux cliquables, ou le chemin à écrire ---

    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
    private readonly TextBox _address = new() { Visibility = Visibility.Collapsed };

    private UIElement BuildAddress()
    {
        _address.Style = (Style)FindResource("SearchBox");
        _address.FontSize = 13;
        System.Windows.Automation.AutomationProperties.SetName(_address, T("Adresse"));
        var clip = new Grid { ClipToBounds = true, Background = Brushes.Transparent };
        // Chemin trop long : c'est la fin qu'on voit
        var holder = new DockPanel { LastChildFill = false };
        DockPanel.SetDock(_crumbs, Dock.Left);
        holder.Children.Add(_crumbs);
        clip.Children.Add(holder); clip.Children.Add(_address);
        clip.SizeChanged += (_, _) => FitCrumbs(clip.ActualWidth);
        _crumbs.SizeChanged += (_, _) => FitCrumbs(clip.ActualWidth);
        clip.MouseLeftButtonDown += (_, _) => EditAddress();
        _address.LostKeyboardFocus += (_, _) => _address.Visibility = StopAddress();
        _address.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) { e.Handled = true; _view.Focus(); }
            if (e.Key != Key.Enter) return;
            e.Handled = true;
            GoTyped(_address.Text);
        };
        var f = Field(clip);
        f.Margin = new Thickness(6, 0, 0, 0);
        return f;
    }

    private Visibility StopAddress() { _crumbs.Visibility = Visibility.Visible; return Visibility.Collapsed; }

    /// <summary>Enlève les premiers morceaux tant que le chemin ne tient pas.</summary>
    private void FitCrumbs(double room)
    {
        if (room <= 0) return;
        double total = 0;
        var parts = _crumbs.Children.OfType<FrameworkElement>().Reverse().ToList();
        for (int i = 0; i < parts.Count; i++)
        {
            if (parts[i].DesiredSize.Width == 0 && parts[i].Visibility == Visibility.Collapsed) parts[i].Tag ??= 0.0;
            double w = parts[i].Visibility == Visibility.Visible && parts[i].ActualWidth > 0 ? parts[i].ActualWidth : parts[i].Tag as double? ?? 60;
            parts[i].Tag = w;
            total += w;
            var v = i > 0 && total > room ? Visibility.Collapsed : Visibility.Visible;
            if (parts[i].Visibility != v) parts[i].Visibility = v;
        }
    }

    private void EditAddress()
    {
        _address.Text = _tab.Path;
        _crumbs.Visibility = Visibility.Hidden;
        _address.Visibility = Visibility.Visible;
        _address.Focus();
        _address.SelectAll();
    }

    /// <summary>Un chemin écrit à la main : dossier (ouvert), fichier (montré dans son dossier), ou rien de connu.</summary>
    private void GoTyped(string text)
    {
        string path = FileRules.Clean(Environment.ExpandEnvironmentVariables(text));
        if (path.Length > 0 && !Path.IsPathFullyQualified(path)) path = _tab.Path.Length > 0 ? Path.Combine(_tab.Path, path) : path;
        _ = Go();
        async Task Go()
        {
            // Un disque réseau absent peut faire attendre : jamais sur ce fil
            var (dir, file) = await Task.Run(() => (path.Length == 0 || FileReader.Exists(path), File.Exists(path)));
            if (dir) Navigate(path);
            else if (file) Navigate(FileRules.Parent(path), new[] { path });
            else { Say(T("Ce dossier est introuvable.")); return; }
            _view.Focus();
        }
    }

    private void ShowCrumbs()
    {
        _crumbs.Children.Clear();
        void Part(string name, string path, bool last)
        {
            if (_crumbs.Children.Count > 0) { var sep = Glyph("\uE76C", 8); sep.Opacity = 0.5; sep.VerticalAlignment = VerticalAlignment.Center; sep.Margin = new Thickness(2, 1, 2, 0); _crumbs.Children.Add(sep); }
            var b = new Button { Style = (Style)FindResource("Flat"), Content = new TextBlock { Text = name, FontSize = 13, Opacity = last ? 1 : 0.75 }, Padding = new Thickness(6, 3, 6, 3), Cursor = Cursors.Arrow, AllowDrop = path.Length > 0 };
            b.Click += (_, _) => { if (!last) Navigate(path); else EditAddress(); };
            DropOn(b, () => path);
            _crumbs.Children.Add(b);
        }
        var crumbs = FileRules.Crumbs(_tab.Path);
        Part(T("Accueil"), "", crumbs.Count == 0);
        for (int i = 0; i < crumbs.Count; i++) Part(crumbs[i].name, crumbs[i].path, i == crumbs.Count - 1);
    }

    // --- Bas de la fenêtre ---

    private readonly System.Windows.Threading.DispatcherTimer _newsGone = new() { Interval = TimeSpan.FromSeconds(9) };

    private UIElement BuildStatus()
    {
        var p = new DockPanel { Margin = new Thickness(16, 0, 12, 4) };
        DockPanel.SetDock(_count, Dock.Left);
        DockPanel.SetDock(_undo, Dock.Right);
        p.Children.Add(_count); p.Children.Add(_undo);
        _news.HorizontalAlignment = HorizontalAlignment.Right;
        _news.Margin = new Thickness(20, 0, 0, 0);
        p.Children.Add(_news);
        _newsGone.Tick += (_, _) => { _newsGone.Stop(); _news.Text = ""; _undo.Visibility = Visibility.Collapsed; };
        return p;
    }

    /// <summary>Un mot en bas à droite, quelques secondes ; <paramref name="undo"/> : avec le bouton « Annuler ».</summary>
    private void Say(string text, bool undo = false)
    {
        _news.Text = text;
        _undo.Visibility = undo && FileOps.CanUndo ? Visibility.Visible : Visibility.Collapsed;
        _newsGone.Stop();
        _newsGone.Start();
    }

    private void ShowCount()
    {
        var chosen = _view.Selection.Selected();
        string text = _tab.Path.Length == 0 && _tab.Query.Length == 0 ? "" : FileRules.CountText(_view.Items.Count);
        if (_tab.Searching) text = T("Recherche… {0}", text);
        else if (_tab.Deep && _view.Items.Count >= FileReader.MaxFound) text += " · " + T("seulement les premiers résultats");
        if (chosen.Count > 0)
        {
            text += (text.Length > 0 ? " · " : "") + (chosen.Count == 1 ? T("1 choisi") : T("{0} choisis", chosen.Count));
            if (chosen.All(c => !c.IsFolder)) text += " · " + FileRules.SizeText(chosen.Sum(c => c.Size));
        }
        _count.Text = text;
    }

    // --- Menus de la barre ---

    private static void Popup(ContextMenu menu, UIElement at)
    {
        menu.PlacementTarget = at;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    internal void AddSortChoices(ItemsControl m)
    {
        foreach (var (by, name) in new[] { (FileSort.Name, "Nom"), (FileSort.Date, "Date de modification"), (FileSort.Created, "Date d'ajout"), (FileSort.Type, "Type"), (FileSort.Size, "Taille") })
            m.Add(name, null, () => { if (_view.SortBy != by) SortBy(by); }, check: _view.SortBy == by);
        m.Line();
        bool time = FileSort.IsTime(_view.SortBy);
        void Way(bool desc) => m.Add(time ? desc ? "Plus récent d'abord" : "Plus ancien d'abord" : desc ? "Décroissant" : "Croissant", null, () => SetSort(_view.SortBy, desc), check: _view.Descending == desc);
        Way(time); Way(!time);
        m.Line();
        m.Add("Utiliser pour tous les dossiers", null, ViewEverywhere);
    }

    internal void AddViewChoices(ItemsControl m)
    {
        m.Add("Grille", null, () => SetView(true), check: _view.IsGrid);
        m.Add("Liste", null, () => SetView(false), check: !_view.IsGrid);
        m.Line();
        AddInfoChoices(m);
    }

    private void AddInfoChoices(ItemsControl m)
    {
        m.Add("Plus d'infos sur les fichiers", null, ToggleDetails, check: Options.Details);
        m.Add("Fichiers cachés", null, () => { Options.ShowHidden = !Options.ShowHidden; App.Current.Settings.Save(); foreach (var w in Files.Windows) { w.ForgetCounts(); w.Reload(); } }, check: Options.ShowHidden);
    }

    private void ShowSort()
    {
        var m = new ContextMenu();
        AddSortChoices(m);
        Popup(m, _modeB);
    }

    private void ShowMore()
    {
        var m = new ContextMenu();
        m.Add("Nouvel onglet", "\uE710", () => OpenTab(""), "Ctrl+T");
        m.Add("Nouvelle fenêtre", "\uE78B", () => Files.Open(_tab.Path, newWindow: true), "Ctrl+N");
        m.Line();
        m.Add("Annuler la dernière action", "\uE7A7", Undo, "Ctrl+Z", FileOps.CanUndo);
        m.Add("Tout sélectionner", "\uE8B3", SelectAll, "Ctrl+A");
        AddInfoChoices(m);
        m.Line();
        m.Add("Ouvrir dans l'Explorateur de Windows", "\uE8A7", () => Files.OpenInWindows(_tab.Path));
        Popup(m, _modeB);
    }
}
