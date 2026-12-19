using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Nacre.Models;
using Nacre.Native;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>Le menu jeux plein écran : covers qui défilent, fond du jeu sélectionné.</summary>
public partial class GameMenuWindow : Window
{
    private Library Lib => App.Current.Library;
    private Settings S => App.Current.Settings;

    // Taille des covers dans le carrousel
    private const double W = 220, H = 330, SelW = 280, SelH = 420, Gap = 26;

    private static readonly (string tag, string label)[] AllFilters =
    {
        ("all", "Tous"), ("installed", "Installés"), ("steam", "Steam"), ("epic", "Epic"),
        ("rockstar", "Rockstar"), ("gog", "GOG"), ("xbox", "Xbox"), ("unofficial", "Moddés & non officiels"), ("other", "Autres"),
    };
    private static readonly (string tag, string label)[] AllSorts = { ("recent", "Récent"), ("name", "A → Z"), ("playtime", "Temps de jeu") };

    private List<GameItem> _list = new();
    private readonly List<Grid> _cells = new();
    private List<string> _filterTags = new();
    private int _sel;
    private Grid _front;
    /// <summary>Marge gauche/droite : le contenu reste dans la zone centrale de l'écran.</summary>
    private double _left = 64;
    private GameItem? _shown;

    private readonly DispatcherTimer _pad = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private readonly DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _heroDelay = new() { Interval = TimeSpan.FromMilliseconds(140) };
    private ushort _lastButtons;
    private int _heldDir;
    private DateTime _nextRepeat;

    public GameMenuWindow()
    {
        InitializeComponent();
        _front = BgA;
        KeyDown += OnKeyDown;
        Deactivated += (_, _) => HideMenu();
        Lib.Changed += () => Dispatcher.BeginInvoke(() => { if (IsVisible) Rebuild(keepSelection: true); });
        _pad.Tick += (_, _) => PollPad();
        _clock.Tick += (_, _) => ClockText.Text = DateTime.Now.ToString("HH:mm");
        _heroDelay.Tick += (_, _) => { _heroDelay.Stop(); _ = LoadHeroAsync(); };
    }

    public void ShowMenu()
    {
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        // Petit écran : tout le contenu est réduit d'un bloc (mêmes proportions que sur un grand écran)
        double fit = SafeArea.Fit;
        MenuContent.LayoutTransform = fit < 1 ? new ScaleTransform(fit, fit) : null;
        _left = Math.Max(64, SafeArea.Side(48)) / fit;
        TopBar.Margin = new Thickness(_left, 0, _left, 0);
        InfoPanel.Margin = new Thickness(_left, 10, 0, 10);
        Hints.Margin = new Thickness(0, 12, _left, 0);
        ClockText.Text = DateTime.Now.ToString("HH:mm");
        Show();
        Activate();
        Focus();
        _sel = 0;
        Rebuild(keepSelection: false);
        _lastButtons = XInput.GetFirst()?.Buttons ?? 0; // évite qu'un bouton déjà appuyé déclenche une action
        _pad.Start();
        _clock.Start();
    }

    public void HideMenu()
    {
        _pad.Stop();
        _clock.Stop();
        Hide();
        // Les grandes images de fond (≈ 5 Mo chacune) ne restent pas en mémoire une fois le menu fermé
        foreach (var g in Lib.Games) g.Hero = null;
        SetBackground(null, blur: false);
        Memory.TrimSoon();
    }

    // ------------------------------------------------------------ filtres et tri

    private void BuildChips()
    {
        var present = Lib.Games.Select(g => g.Platform).ToHashSet();
        bool unofficial = Lib.Games.Any(g => g.Platform == Platform.NonOfficiel || g.IsModded);
        _filterTags = AllFilters.Where(f => f.tag switch
        {
            "steam" => present.Contains(Platform.Steam),
            "epic" => present.Contains(Platform.Epic),
            "rockstar" => present.Contains(Platform.Rockstar),
            "gog" => present.Contains(Platform.GOG),
            "xbox" => present.Contains(Platform.Xbox),
            "unofficial" => unofficial,
            "other" => present.Contains(Platform.Autre),
            _ => true,
        }).Select(f => f.tag).ToList();
        if (!_filterTags.Contains(S.MenuFilter)) S.MenuFilter = "all";

        Filters.Children.Clear();
        foreach (var tag in _filterTags)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Chip"), GroupName = "menufilter", Tag = tag,
                Content = AllFilters.First(f => f.tag == tag).label, IsChecked = tag == S.MenuFilter,
            };
            rb.Checked += (_, _) => { S.MenuFilter = tag; S.Save(); _sel = 0; Rebuild(false); };
            Filters.Children.Add(rb);
        }

        Sorts.Children.Clear();
        foreach (var (tag, label) in AllSorts)
        {
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Chip"), GroupName = "menusort", Tag = tag, Content = label, IsChecked = tag == S.MenuSort,
            };
            rb.Checked += (_, _) => { S.MenuSort = tag; S.Save(); _sel = 0; Rebuild(false); };
            Sorts.Children.Add(rb);
        }
    }

    private void StepFilter(int dir)
    {
        if (_filterTags.Count == 0) return;
        int i = (_filterTags.IndexOf(S.MenuFilter) + dir + _filterTags.Count) % _filterTags.Count;
        ((RadioButton)Filters.Children[i]).IsChecked = true;
    }

    private void StepSort()
    {
        int i = (Array.FindIndex(AllSorts, s => s.tag == S.MenuSort) + 1) % AllSorts.Length;
        ((RadioButton)Sorts.Children[i]).IsChecked = true;
    }

    // ------------------------------------------------------------ carrousel

    private void Rebuild(bool keepSelection)
    {
        var previous = keepSelection && _sel < _list.Count ? _list[_sel] : null;
        BuildChips();
        _list = Library.SortGames(Library.FilterGames(Lib.Games, S.MenuFilter), S.MenuSort).ToList();
        _sel = previous != null ? Math.Max(0, _list.IndexOf(previous)) : 0;

        Track.Children.Clear();
        _cells.Clear();
        var template = (DataTemplate)FindResource("CoverTemplate");
        for (int i = 0; i < _list.Count; i++)
        {
            int index = i;
            var content = new ContentControl { Content = _list[i], ContentTemplate = template };
            var ring = new Border
            {
                CornerRadius = new CornerRadius(16), BorderBrush = Brushes.White, BorderThickness = new Thickness(3.5),
                Margin = new Thickness(-7), Opacity = 0, IsHitTestVisible = false,
            };
            var cell = new Grid { Cursor = Cursors.Hand, Background = Brushes.Transparent };
            cell.Children.Add(content);
            cell.Children.Add(ring);
            cell.Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 6, Opacity = 0.55 };
            cell.MouseLeftButtonUp += (_, e) =>
            {
                if (index == _sel) Launch();
                else Select(index);
                e.Handled = true;
            };
            Track.Children.Add(cell);
            _cells.Add(cell);
        }

        EmptyText.Visibility = _list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        Layout(animate: false);
        ShowInfo();
    }

    private double XOf(int i) => i * (W + Gap) + (i > _sel ? SelW - W : 0);

    private void Layout(bool animate)
    {
        double railH = Rail.Height;
        for (int i = 0; i < _cells.Count; i++)
        {
            var c = _cells[i];
            bool sel = i == _sel;
            double w = sel ? SelW : W, h = sel ? SelH : H;
            double x = XOf(i), y = railH - h - 10;
            double opacity = sel ? 1 : (i < _sel ? 0.25 : 0.62);
            var ring = (Border)c.Children[1];
            // On n'anime que ce qui est à l'écran
            bool near = animate && i >= _sel - 3 && i <= _sel + 14;
            Apply(c, WidthProperty, w, near);
            Apply(c, HeightProperty, h, near);
            Apply(c, Canvas.LeftProperty, x, near);
            Apply(c, Canvas.TopProperty, y, near);
            Apply(c, OpacityProperty, opacity, near);
            Apply(ring, OpacityProperty, sel ? 1.0 : 0.0, near);
        }
        Apply(TrackShift, TranslateTransform.XProperty, _cells.Count > 0 ? _left - XOf(_sel) : _left, animate);
    }

    private static void Apply(Animatable target, DependencyProperty p, double value, bool animate)
    {
        if (animate) target.BeginAnimation(p, Motion.To(Motion.Enter, value));
        else { target.BeginAnimation(p, null); target.SetValue(p, value); }
    }

    private static void Apply(UIElement target, DependencyProperty p, double value, bool animate)
    {
        if (animate) target.BeginAnimation(p, Motion.To(Motion.Enter, value));
        else { target.BeginAnimation(p, null); target.SetValue(p, value); }
    }

    private void Select(int index)
    {
        if (_list.Count == 0) return;
        index = Math.Clamp(index, 0, _list.Count - 1);
        if (index == _sel) return;
        _sel = index;
        Layout(animate: true);
        ShowInfo();
    }

    // ------------------------------------------------------------ infos + fond

    private void ShowInfo()
    {
        if (_list.Count == 0)
        {
            TitleText.Text = "";
            LogoImg.Visibility = Visibility.Collapsed;
            MetaPanel.Children.Clear();
            PlayButton.Visibility = FolderButton.Visibility = Visibility.Collapsed;
            SetBackground(null, blur: false);
            return;
        }
        var g = _list[_sel];
        _shown = g;
        TitleText.Text = g.Name;
        UpdateLogo(g);

        MetaPanel.Children.Clear();
        AddBadge(g.PlatformLabel, strong: true);
        AddBadge(g.Installed ? "Installé" : "Non installé");
        AddBadge(g.PlaytimeLabel);
        AddBadge(g.LastPlayedLabel);

        PlayButton.Visibility = Visibility.Visible;
        PlayText.Text = g.Installed ? "▶  Jouer" : "⬇  Installer";
        PlayButton.IsEnabled = (g.Installed ? g.LaunchTarget : g.InstallTarget) != null;
        FolderButton.Visibility = g.InstallDir != null && Directory.Exists(g.InstallDir) ? Visibility.Visible : Visibility.Collapsed;

        // Fond provisoire : la cover floutée, en attendant l'image de fond
        if (g.Hero != null) SetBackground(g.Hero, blur: false);
        else SetBackground(g.HasCover ? g.Cover : null, blur: true);
        _heroDelay.Stop();
        _heroDelay.Start();
    }

    private void UpdateLogo(GameItem g)
    {
        bool hasLogo = g.Logo != null;
        LogoImg.Source = g.Logo;
        LogoImg.Visibility = hasLogo ? Visibility.Visible : Visibility.Collapsed;
        TitleText.Visibility = hasLogo ? Visibility.Collapsed : Visibility.Visible;
    }

    private async Task LoadHeroAsync()
    {
        var g = _shown;
        if (g == null) return;
        await Lib.Covers.EnsureHeroAsync(g);
        if (g != _shown) return;
        if (g.Hero != null) SetBackground(g.Hero, blur: false);
        UpdateLogo(g);
    }

    private void AddBadge(string text, bool strong = false)
    {
        MetaPanel.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(strong ? (byte)0xE6 : (byte)0x33, 255, 255, 255)),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 10, 8),
            Child = new TextBlock
            {
                Text = text, FontSize = 16.5,
                Foreground = strong ? Brushes.Black : Brushes.White,
                FontWeight = strong ? FontWeights.SemiBold : FontWeights.Normal,
            },
        });
    }

    private object? _frontKey;

    private void SetBackground(ImageSource? img, bool blur)
    {
        var key = (img, blur);
        if (Equals(_frontKey, key)) return;
        _frontKey = key;
        var back = _front == BgA ? BgB : BgA;
        var (fill, fg) = back == BgA ? (BgAFill, BgAFg) : (BgBFill, BgBFg);
        fill.Source = img;
        fill.Effect = new BlurEffect { Radius = blur ? 60 : 90, KernelType = KernelType.Gaussian };
        fill.Opacity = blur ? 1 : 0.7;
        fg.Source = blur ? null : img;
        if (!blur && img != null)
        {
            // L'image nette occupe toute la largeur ; on limite le zoom au strict nécessaire.
            double w = ActualWidth > 0 ? ActualWidth : SystemParameters.PrimaryScreenWidth;
            double h = ActualHeight > 0 ? ActualHeight : SystemParameters.PrimaryScreenHeight;
            double aspect = img.Width / Math.Max(1, img.Height);
            fg.Width = w;
            fg.Height = Math.Min(h, Math.Max(w / aspect, h * 0.8));
        }
        Motion.Run(back, OpacityProperty, Motion.FadeSlow, 1, from: 0);
        Motion.Run(_front, OpacityProperty, Motion.FadeSlow, 0);
        _front = back;
    }

    // ------------------------------------------------------------ actions

    private void Launch()
    {
        if (_list.Count == 0) return;
        var g = _list[_sel];
        Lib.Launch(g);
        HideMenu();
    }

    private void Play_Click(object sender, RoutedEventArgs e) => Launch();
    private void Close_Click(object sender, RoutedEventArgs e) => HideMenu();

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (_list.Count == 0) return;
        Library.OpenFolder(_list[_sel].InstallDir);
        HideMenu();
    }

    private void Rail_MouseWheel(object sender, MouseWheelEventArgs e) => Select(_sel + (e.Delta < 0 ? 1 : -1));

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Right: Select(_sel + 1); break;
            case Key.Left: Select(_sel - 1); break;
            case Key.Home: Select(0); break;
            case Key.End: Select(_list.Count - 1); break;
            case Key.Enter:
            case Key.Space: Launch(); break;
            case Key.Escape:
            case Key.Back: HideMenu(); break;
            case Key.PageDown:
            case Key.E: StepFilter(1); break;
            case Key.PageUp:
            case Key.Q: StepFilter(-1); break;
            default: return;
        }
        e.Handled = true;
    }

    // ------------------------------------------------------------ manette

    private void PollPad()
    {
        var pad = XInput.GetFirst();
        if (pad is not XInput.Gamepad p) { _heldDir = 0; return; }
        ushort b = p.Buttons;
        bool Pressed(ushort mask) => (b & mask) != 0 && (_lastButtons & mask) == 0;

        if (Pressed(XInput.A)) Launch();
        else if (Pressed(XInput.B)) HideMenu();
        else if (Pressed(XInput.RB)) StepFilter(1);
        else if (Pressed(XInput.LB)) StepFilter(-1);
        else if (Pressed(XInput.Y)) StepSort();
        _lastButtons = b;

        int dir = (b & XInput.DPadRight) != 0 || p.ThumbLX > 16000 ? 1
                : (b & XInput.DPadLeft) != 0 || p.ThumbLX < -16000 ? -1 : 0;
        var now = DateTime.Now;
        if (dir == 0) { _heldDir = 0; return; }
        if (dir != _heldDir)
        {
            _heldDir = dir;
            _nextRepeat = now.AddMilliseconds(380);
            Select(_sel + dir);
        }
        else if (now >= _nextRepeat)
        {
            _nextRepeat = now.AddMilliseconds(110);
            Select(_sel + dir);
        }
    }
}
