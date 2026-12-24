using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Nacre.Models;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>Le bureau (option B) : horloge, recherche, Applications / Jeux avec tri.</summary>
public partial class DesktopWindow : Window
{
    private Library Lib => App.Current.Library;
    private Settings S => App.Current.Settings;

    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private IntPtr _hwnd;
    private bool _allowClose;
    private bool _ready;

    public DesktopWindow()
    {
        InitializeComponent();
        SourceInitialized += OnSourceInitialized;
        Loaded += (_, _) => FitToWorkArea();
        SystemParameters.StaticPropertyChanged += (_, e) => { if (e.PropertyName == nameof(SystemParameters.WorkArea)) FitToWorkArea(); };
        // Nouvelle résolution ou nouvelle mise à l'échelle : le bureau, l'heure et les widgets s'adaptent
        Services.Screens.OnResize(Dispatcher, () =>
        {
            FitToWorkArea();
            ApplyClock();
            // Le fond est préparé à la taille de l'écran : refait si elle change (sinon flou ou mal cadré)
            if (_wallpaperFor != ScreenSize) LoadWallpaper();
        });
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.Desktop) Dispatcher.BeginInvoke(LoadWallpaper);
        };
        Closing += OnClosing;
        PreviewKeyDown += OnPreviewKeyDown;
        PreviewKeyUp += MenuByKey;
        PreviewTextInput += OnPreviewTextInput;

        _timer.Tick += (_, _) => Tick();
        _timer.Start();
        Tick();
        LoadWallpaper();
        RestoreChoices();
        InitDock();
        Deactivated += (_, _) => { if (_expanded && _onTop) Collapse(); };
        Glass.Track(ShellShadow);
        Services.Theme.Changed += () => ShellShadow.CornerRadius = new CornerRadius(30 * Glass.Roundness);
        InitWidgets();
        InitClock();
        Services.Theme.Changed += FollowBackdrop;
        Lib.Changed += () => Dispatcher.BeginInvoke(Refresh);
        _ready = true;
        Refresh();
    }

    // ------------------------------------------------------------ fenêtre « bureau »

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _hwnd = new WindowInteropHelper(this).Handle;
        var ex = GetWindowLongPtr(_hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(_hwnd, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW)); // pas dans Alt+Tab
        // Rattachée au bureau Windows (Progman) : toujours juste au-dessus de lui, et visible avec Win+D.
        var progman = FindWindow("Progman", null);
        if (progman != IntPtr.Zero) SetWindowLongPtr(_hwnd, -8 /* GWLP_HWNDPARENT */, progman);
        HwndSource.FromHwnd(_hwnd).AddHook(WndProc);
        MakeSeeThrough(HwndSource.FromHwnd(_hwnd)); // laisse voir un fond animé (Wallpaper Engine)
        SetProp(_hwnd, "NonRudeHWND", new IntPtr(1)); // même à la taille de l'écran, Windows ne doit pas nous prendre pour un plein écran
    }

    /// <summary>Le bureau reste toujours derrière les autres fenêtres.</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_WINDOWPOSCHANGING && !_onTop)
        {
            var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);
            pos.hwndInsertAfter = HWND_BOTTOM;
            pos.flags &= ~SWP_NOZORDER;
            Marshal.StructureToPtr(pos, lParam, false);
        }
        return IntPtr.Zero;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] private static extern bool SetProp(IntPtr h, string name, IntPtr value);

    private void FitToWorkArea()
    {
        var wa = SystemParameters.WorkArea;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        // Le bureau passe aussi sous la barre (pas de bande différente en bas) ; le contenu s'arrête au-dessus.
        // 1 pixel de moins que l'écran : sinon Wallpaper Engine nous prend pour un jeu en plein écran et met son fond en pause.
        // Avec le fond d'une ambiance, rien à voir dessous : on couvre tout (sinon une ligne du fond de Windows dépasse en bas).
        Height = SystemParameters.PrimaryScreenHeight - (_backdropKey.Length > 0 ? 0 : 1);
        double under = Math.Max(0, SystemParameters.PrimaryScreenHeight - wa.Bottom);
        // Barre en haut de l'écran : les boutons du haut, l'heure et les widgets passent dessous
        double over = Math.Max(0, wa.Top);
        Body.Margin = new Thickness(SafeArea.Side(40), 34 + over, SafeArea.Side(40), 18 + under);
        WidgetLayer.Margin = ZoneLayer.Margin = new Thickness(24, 24 + over, 24, 24 + under);
        if (IsLoaded) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, RecheckWidgets);
    }

    private void Tick()
    {
        var now = DateTime.Now;
        ClockText.Text = now.ToString(ClockPattern, CultureInfo.InvariantCulture);
        var date = now.ToString("dddd d MMMM", L.Culture);
        DateText.Text = char.ToUpper(date[0]) + date[1..];

        CheckLiveWallpaper();
        // « Afficher le bureau » (Win+D) peut réduire notre fenêtre : on la remet.
        if (_hwnd != IntPtr.Zero && (IsIconic(_hwnd) || !IsWindowVisible(_hwnd)))
            ShowWindow(_hwnd, SW_SHOWNOACTIVATE);
    }

    private bool? _live;
    private int _liveCheck;

    /// <summary>Le fond dessiné affiché (ambiance et couleur) ; vide = le fond de l'utilisateur.</summary>
    private string _backdropKey = "";
    private static string BackdropKey(ThemeSettings t) => t.Backdrop.Length == 0 ? "" : Backdrops.IsPicture(t.Backdrop) ? t.Backdrop : t.Backdrop + Theme.AccentOf(t);
    /// <summary>Ce que montre l'image du bureau (fond ou fichier, avec sa date, et la taille) : inutile de relire la même.</summary>
    private string? _shown;

    /// <summary>Nouvelle ambiance (ou nouvelle couleur) : le fond change avec elle, en fondu.</summary>
    private void FollowBackdrop()
    {
        if (BackdropKey(Theme.Current) == _backdropKey) return;
        LoadWallpaper();
        if (!_overApps && WallpaperHost.Opacity > 0) Motion.Run(Wallpaper, OpacityProperty, Motion.FadeSlow, 1, from: 0.35);
    }

    private (int w, int h) _wallpaperFor;
    private static (int w, int h) ScreenSize => (GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN));

    /// <summary>L'image perso essayée dans les paramètres, pas encore enregistrée (null dedans = le fond de Windows).</summary>
    public (string? path, bool on) TryPicture { get; set; }
    private string? OwnPicture => TryPicture.on ? TryPicture.path : S.WallpaperPath;

    private void LoadWallpaper()
    {
        _wallpaperFor = ScreenSize;
        var theme = Theme.Current;
        _backdropKey = BackdropKey(theme);
        Shade.Opacity = Backdrops.Shade(theme.Backdrop);
        Height = SystemParameters.PrimaryScreenHeight - (_backdropKey.Length > 0 ? 0 : 1);
        if (_backdropKey.Length > 0)
        {
            // Préparé une seule fois, à la forme de l'écran
            int sw = Math.Max(1, GetSystemMetrics(SM_CXSCREEN)), sh = Math.Max(1, GetSystemMetrics(SM_CYSCREEN));
            var (w, h) = Backdrops.SizeFor(theme.Backdrop, sw, sh);
            _live = false;
            ShowWallpaperImage(true);
            var drawn = $"{_backdropKey}|{w}x{h}";
            if (drawn == _shown) return;
            Wallpaper.Source = Backdrops.Draw(theme.Backdrop, Theme.AccentOf(theme), w, h);
            _shown = drawn;
            Memory.TrimSoon();
            return;
        }
        var path = OwnPicture is string p && File.Exists(p) ? p : GetWallpaperPath();
        _live = OwnPicture == null && LiveWallpaper.IsRunning;
        // Fond animé : on le laisse voir à travers le bureau ; son aperçu sert au flou du verre.
        // Windows garde le même nom de fichier quand son fond change : la date compte aussi
        var file = _live == true || path == null ? null : $"{path}|{File.GetLastWriteTimeUtc(path).Ticks}|{Memory.ScreenPixelWidth}";
        if (file == null || file != _shown)
            Wallpaper.Source = (_live == true ? LiveWallpaper.Snapshot() : null)
                               ?? (path != null ? CoverService.LoadFile(path, Memory.ScreenPixelWidth) : null);
        _shown = Wallpaper.Source != null ? file : null;
        ShowWallpaperImage(_live != true);
        if (_live == true) LiveWallpaper.HideDesktopIcons(); else LiveWallpaper.RestoreDesktopIcons();
        if (_live == true) _ = UseVideoFrameAsync();
    }

    /// <summary>Remplace l'aperçu par une vraie image de la vidéo (plus grande, bon cadrage).</summary>
    private async Task UseVideoFrameAsync()
    {
        if (await LiveWallpaper.VideoFrameAsync() is System.Windows.Media.ImageSource frame && _live == true) Wallpaper.Source = frame;
    }

    /// <summary>Image du fond visible (fond fixe, ou bureau passé devant les fenêtres) ou non (fond animé).</summary>
    private void ShowWallpaperImage(bool show) => WallpaperHost.Opacity = show ? 1 : 0;

    /// <summary>Wallpaper Engine lancé ou fermé après Nacre.</summary>
    private void CheckLiveWallpaper()
    {
        if (++_liveCheck % 5 != 0 || _backdropKey.Length > 0 || OwnPicture != null) return;
        if (LiveWallpaper.IsRunning != _live) LoadWallpaper();
    }

    public void ReloadWallpaper() => LoadWallpaper();

    public void AllowClose() { _allowClose = true; Close(); }

    private void OnClosing(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_allowClose) return;
        e.Cancel = true;
        // Alt+F4 sur le bureau : comme sous Windows, on propose d'éteindre.
        try
        {
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application")!)!;
            shell.ShutdownWindows();
        }
        catch { }
    }

    // ------------------------------------------------------------ choix d'affichage

    private void RestoreChoices()
    {
        (S.DesktopTab switch { "games" => TabGames, "all" => TabAll, _ => TabApps }).IsChecked = true;
        Check(AppControls, S.AppSort, "appsort");
        Check(GameControls, S.GameSort, "gamesort");
        Check(GameControls, S.GameFilter, "gamefilter");
    }

    private static void Check(Panel panel, string tag, string group)
    {
        foreach (var rb in panel.Children.OfType<RadioButton>())
            if (rb.GroupName == group && (string)rb.Tag == tag) { rb.IsChecked = true; return; }
        panel.Children.OfType<RadioButton>().FirstOrDefault(r => r.GroupName == group)!.IsChecked = true;
    }

    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        S.DesktopTab = TabGames.IsChecked == true ? "games" : TabAll.IsChecked == true ? "all" : "apps";
        if (!_ready) return;
        S.Save();
        Refresh();
    }

    private void AppSort_Checked(object sender, RoutedEventArgs e) => SetChoice(() => S.AppSort = (string)((FrameworkElement)sender).Tag);
    private void GameSort_Checked(object sender, RoutedEventArgs e) => SetChoice(() => S.GameSort = (string)((FrameworkElement)sender).Tag);
    private void GameFilter_Checked(object sender, RoutedEventArgs e) => SetChoice(() => S.GameFilter = (string)((FrameworkElement)sender).Tag);

    private void SetChoice(Action set)
    {
        set();
        if (!_ready) return;
        S.Save();
        Refresh();
    }

    // ------------------------------------------------------------ affichage des listes

    private static bool Matches(string name, string query) =>
        query.Length == 0 || CultureInfo.CurrentCulture.CompareInfo.IndexOf(name, query,
            CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace) >= 0;

    private List<AppItem> _shownApps = new();
    private List<GameItem> _shownGames = new();

    private void Refresh()
    {
        if (!_ready) return;
        bool games = S.DesktopTab == "games";
        var q = SearchBox.Text.Trim();
        SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;

        AppControls.Visibility = games ? Visibility.Collapsed : Visibility.Visible;
        GameControls.Visibility = games ? Visibility.Visible : Visibility.Collapsed;
        AppsScroll.Visibility = games ? Visibility.Collapsed : Visibility.Visible;
        GamesScroll.Visibility = games ? Visibility.Visible : Visibility.Collapsed;

        if (games)
        {
            _shownGames = Library.SortGames(Library.FilterGames(Lib.Games, S.GameFilter).Where(g => Matches(g.Name, q)), S.GameSort).ToList();
            GamesList.ItemsSource = _shownGames;
            EmptyText.Text = Lib.Games.Count == 0 ? "Recherche de tes jeux…" : "Aucun jeu ne correspond.";
            EmptyText.Visibility = _shownGames.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        else
        {
            // « Mes applis » : les favorites ; une recherche porte toujours sur toutes les applis.
            bool home = S.DesktopTab == "apps" && q.Length == 0;
            var source = home ? Lib.Apps.Where(a => a.IsHome) : Lib.Apps.Where(a => Matches(a.Name, q));
            _shownApps = Lib.SortApps(source, S.AppSort).ToList();
            AppsList.ItemTemplate = (DataTemplate)FindResource(home ? "HomeTile" : "AppTile");
            AppsList.ItemsSource = _shownApps;
            EmptyText.Text = Lib.Apps.Count == 0 ? "Chargement des applications…"
                : home ? "Aucune appli ici pour l'instant." : "Aucune application ne correspond.";
            EmptyText.Visibility = _shownApps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        HomeHint.Visibility = !games && S.DesktopTab == "apps" && q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        StatusText.Text = Lib.Status ?? "";
        StatusText.Visibility = string.IsNullOrEmpty(Lib.Status) ? Visibility.Collapsed : Visibility.Visible;
    }

    // ------------------------------------------------------------ recherche

    private void Search_TextChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void Search_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            if (S.DesktopTab == "games" && _shownGames.Count > 0) Lib.Launch(_shownGames[0]);
            else if (S.DesktopTab != "games" && _shownApps.Count > 0) Lib.Launch(_shownApps[0]);
            SearchBox.Clear();
            Collapse();
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            if (SearchBox.Text.Length > 0) SearchBox.Clear(); else Collapse();
            e.Handled = true;
        }
    }

    /// <summary>Taper n'importe où sur le bureau lance la recherche.</summary>
    private void OnPreviewTextInput(object sender, TextCompositionEventArgs e)
    {
        if (SearchBox.IsKeyboardFocused || _editing || string.IsNullOrWhiteSpace(e.Text) || char.IsControl(e.Text[0])) return;
        if (Keyboard.FocusedElement is TextBox) return; // saisie dans un widget (note, ville…)
        Expand(focusSearch: true);
        SearchBox.Focus();
        SearchBox.AppendText(e.Text);
        SearchBox.CaretIndex = SearchBox.Text.Length;
        e.Handled = true;
    }

    /// <summary>Touche Menu ou Maj + F10 : le menu du bureau, au milieu (sauf sur un widget, une appli ou un texte, qui ont le leur).</summary>
    private void MenuByKey(object sender, KeyEventArgs e)
    {
        if (Menus.IsMenuKey(e) && !_expanded && _gallery == null && Keyboard.FocusedElement is not TextBox && WidgetUnder(Keyboard.FocusedElement as DependencyObject) == null)
        {
            e.Handled = true;
            BuildMenu().Show(Root, new Rect(Root.ActualWidth / 2 - 130, Root.ActualHeight * 0.3, 1, 1));
        }
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        MenuByKey(sender, e);
        if (e.Handled) return;
        if (e.Key != Key.Escape) return;
        if (SearchBox.Text.Length > 0) SearchBox.Clear();
        else if (_expanded) Collapse();
        else if (_editing) StopEditing();
    }

    private static WidgetHost? WidgetUnder(DependencyObject? d)
    {
        while (d is System.Windows.Media.Visual && d is not WidgetHost) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        return d as WidgetHost;
    }

    // ------------------------------------------------------------ actions sur les applis

    private static T? Item<T>(object sender) where T : class => (sender as FrameworkElement)?.DataContext as T;

    private void App_Click(object sender, RoutedEventArgs e)
    {
        if (Item<AppItem>(sender) is AppItem a) { Lib.Launch(a); Collapse(); }
    }

    private void AppMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || menu.DataContext is not AppItem a) return;
        ((MenuItem)menu.Items[1]).Header = a.IsHome ? "Retirer de Mes applis" : "Ajouter à Mes applis";
        ((MenuItem)menu.Items[2]).Header = Lib.InDock(a) ? "Retirer du dock" : "Ajouter au dock";
    }

    private void AppHome_Click(object sender, RoutedEventArgs e)
    {
        if (Item<AppItem>(sender) is AppItem a) Lib.SetHome(a, !a.IsHome);
    }

    private void AppToGame_Click(object sender, RoutedEventArgs e)
    {
        if (Item<AppItem>(sender) is AppItem a) Lib.MarkAsGame(a);
    }

    private void AppHide_Click(object sender, RoutedEventArgs e)
    {
        if (Item<AppItem>(sender) is AppItem a) Lib.Hide(a.HideId);
    }

    // ------------------------------------------------------------ actions sur les jeux

    private void Game_Click(object sender, RoutedEventArgs e)
    {
        if (Item<GameItem>(sender) is GameItem g) { Lib.Launch(g); Collapse(); }
    }

    private void GameMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || menu.DataContext is not GameItem g) return;
        var items = menu.Items.OfType<MenuItem>().ToList();
        items[0].Header = g.Installed ? "Jouer" : "Installer";
        items[^1].Visibility = g.IsManual ? Visibility.Visible : Visibility.Collapsed;
        items[3].IsEnabled = g.InstallDir != null && Directory.Exists(g.InstallDir);
    }

    private void GameRename_Click(object sender, RoutedEventArgs e)
    {
        if (Item<GameItem>(sender) is not GameItem g) return;
        var name = InputWindow.Ask(this, "Renommer le jeu", "Nouveau nom :", g.Name);
        if (name != null) Lib.Rename(g.Id, name);
    }

    private void GameCover_Click(object sender, RoutedEventArgs e)
    {
        if (Item<GameItem>(sender) is not GameItem g) return;
        var dlg = new OpenFileDialog
        {
            Title = T("Choisis une cover pour « {0} » (idéalement en portrait, 600×900)", g.Name),
            Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp",
        };
        if (dlg.ShowDialog(this) == true) Lib.SetCover(g, dlg.FileName);
    }

    private void GameFolder_Click(object sender, RoutedEventArgs e) => Library.OpenFolder(Item<GameItem>(sender)?.InstallDir);

    private void GameToApp_Click(object sender, RoutedEventArgs e)
    {
        if (Item<GameItem>(sender) is GameItem g) Lib.MarkAsApp(g);
    }

    private void GameHide_Click(object sender, RoutedEventArgs e)
    {
        if (Item<GameItem>(sender) is GameItem g) Lib.Hide(g.Id);
    }

    private void GameRemove_Click(object sender, RoutedEventArgs e)
    {
        if (Item<GameItem>(sender) is GameItem g && g.IsManual &&
            MessageBox.Show(this, T("Retirer « {0} » de Nacre ?\n(Le jeu n'est pas supprimé du disque.)", g.Name), "Nacre",
                MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            Lib.RemoveManualGame(g.Id);
    }

    private void AddGame_Click(object sender, RoutedEventArgs e) => AddGameWindow.Open(this);

    // ------------------------------------------------------------ boutons du haut

    private void GameMenu_Click(object sender, RoutedEventArgs e) => App.Current.OpenGameMenu();
    private void Settings_Click(object sender, RoutedEventArgs e) => App.Current.OpenSettings();
}
