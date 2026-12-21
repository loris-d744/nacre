using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Nacre.Models;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// La « Dynamic Island » en haut au milieu de l'écran : elle sort quand la souris touche le haut de l'écran
/// au milieu (même en glissant un fichier). Elle montre la musique en cours, une étagère où poser des fichiers
/// avant de les déplacer ailleurs, et des raccourcis d'applis au choix. Chaque partie se désactive dans
/// Paramètres > Personnaliser. Rangée, la fenêtre est cachée et ne consomme rien.
/// </summary>
public sealed class IslandWindow : Window
{
    private const double PillW = 190, PillH = 34, Top0 = 8;
    private readonly Border _shell;
    private readonly Glass _glass;
    private readonly Border _shadow;
    private readonly ContentControl _content = new();
    private readonly TranslateTransform _drop = new();
    private readonly DispatcherTimer _watch = new() { Interval = TimeSpan.FromMilliseconds(90) };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool _open, _dragOver;
    private DateTime _leftAt = DateTime.MaxValue;
    private Size _target;

    private static Settings S => App.Current.Settings;
    private static ThemeSettings T => Theme.Current;
    private static readonly FontFamily IconFont = (FontFamily)Application.Current.Resources["IconFont"];

    public bool IsOpen => _open;

    /// <summary>Mode vitrine : l'île reste ouverte même sans la souris.</summary>
    internal bool TestHold { get; set; }

    public IslandWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        AllowDrop = true;
        Title = T("Nacre — île");
        SetResourceReference(FontFamilyProperty, "UiFont");
        Foreground = Brushes.White;
        Width = 900;
        Height = 300;

        // Même verre liquide que le dock et les volets, avec la même ombre (seulement autour du verre)
        _glass = new Glass { CornerRadius = 26, Body = _content };
        _shadow = new Border
        {
            Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.4 },
        };
        Glass.HollowShadow(_shadow);
        _content.Opacity = 0;
        _shell = new Border
        {
            Width = PillW, Height = PillH, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, Top0, 0, 0), RenderTransform = _drop,
            Child = new Grid { Children = { _shadow, _glass } },
        };
        _shell.SizeChanged += (_, _) => Reshape();
        Content = _shell;

        _watch.Tick += (_, _) => WatchMouse();
        _tick.Tick += (_, _) => UpdateLive();
        NowPlaying.Changed += OnMusic;
        Theme.Changed += () => { if (_open) Rebuild(animate: true); };

        DragEnter += OnDragOver;
        DragOver += OnDragOver;
        DragLeave += (_, _) => { _dragOver = false; HighlightShelf(false); };
        Drop += OnDrop;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW | 0x08000000 /* WS_EX_NOACTIVATE */) & ~WS_EX_APPWINDOW));
        };
    }

    /// <summary>Coins toujours en demi-cercle sur la pilule, plus doux une fois dépliée.</summary>
    private void Reshape()
    {
        double h = _shell.ActualHeight;
        double r = h <= PillH + 4 ? h / 2 : Math.Min(h / 2, 30 * Glass.Roundness);
        _shadow.CornerRadius = new CornerRadius(r);
        _glass.CornerRadius = r / Math.Max(0.1, Glass.Roundness);
    }

    // ------------------------------------------------------------ ouverture / fermeture

    /// <summary>Appelé par la surveillance du haut de l'écran (souris tout en haut, au milieu).</summary>
    public void Open()
    {
        if (_open) { _leftAt = DateTime.MaxValue; return; }
        if (_level) { _level = false; _levelLife.Stop(); } // la souris passe avant l'indicateur de volume
        _open = true;
        _leftAt = DateTime.MaxValue;
        double sw = SystemParameters.PrimaryScreenWidth;
        Left = (sw - Width) / 2;
        Top = 0;
        _shell.Width = PillW;
        _shell.Height = PillH;
        Show();
        Rebuild(animate: false);
        _watch.Start();
        _tick.Start();

        // La pilule tombe du haut de l'écran, puis s'étire en grand (ressort)
        Motion.Run(_drop, TranslateTransform.YProperty, Motion.Enter, 0, from: -60, then: () => { if (_open) Grow(); });
        Motion.Run(_shell, OpacityProperty, Motion.FadeFast, 1, from: 0);
        Motion.Follow(Motion.Enter);
    }

    private void Grow()
    {
        Motion.Run(_shell, WidthProperty, Motion.Grow, _target.Width);
        Motion.Run(_shell, HeightProperty, Motion.Grow, _target.Height);
        Motion.Run(_content, OpacityProperty, Motion.Fade, 1, delay: 140);
        Motion.Follow(Motion.Grow);
    }

    public void Close_()
    {
        if (!_open) return;
        _open = false;
        _watch.Stop();
        _tick.Stop();
        Motion.Run(_content, OpacityProperty, Motion.FadeFast, 0);
        Motion.Run(_shell, WidthProperty, Motion.Exit, PillW);
        Motion.Run(_shell, HeightProperty, Motion.Exit, PillH, then: () =>
        {
            if (_open) return;
            var leave = Motion.Exit with { Ms = 180 };
            Motion.Run(_drop, TranslateTransform.YProperty, leave, -60, then: () => { if (!_open && !_level) { Hide(); _content.Content = null; } });
            Motion.Run(_shell, OpacityProperty, Motion.FadeFast with { Ms = 180 }, 0);
            Motion.Follow(leave);
        });
        Motion.Follow(Motion.Exit);
    }

    // ------------------------------------------------------------ indicateur de volume et de luminosité

    private const double LevelW = 300, LevelH = 46, TrackW = 172;
    private readonly DispatcherTimer _levelLife = new() { Interval = TimeSpan.FromMilliseconds(1600) };
    private bool _level;
    private TextBlock? _levelGlyph, _levelPct;
    private Border? _levelFill;

    /// <summary>
    /// L'indicateur des touches de volume et de luminosité : la pilule tombe du haut, s'étire, montre le niveau, puis
    /// repart toute seule. Rien si l'île est déjà dépliée par la souris.
    /// </summary>
    public void ShowLevel(string glyph, double value, string text)
    {
        if (_open) return;
        if (!_level)
        {
            if (!_levelHooked) { _levelLife.Tick += (_, _) => HideLevel(); _levelHooked = true; }
            _level = true;
            BuildLevel();
            Left = (SystemParameters.PrimaryScreenWidth - Width) / 2;
            Top = 0;
            bool shown = IsVisible && _shell.Opacity > 0.5;
            if (!shown)
            {
                _shell.Width = PillW;
                _shell.Height = PillH;
                _content.Opacity = 0;
                Show();
                Motion.Run(_drop, TranslateTransform.YProperty, Motion.Enter, 0, from: -60);
                Motion.Run(_shell, OpacityProperty, Motion.FadeFast, 1, from: 0);
            }
            else Motion.Run(_drop, TranslateTransform.YProperty, Motion.Enter, 0);
            Motion.Run(_shell, WidthProperty, Motion.Grow, LevelW);
            Motion.Run(_shell, HeightProperty, Motion.Grow, LevelH);
            Motion.Run(_content, OpacityProperty, Motion.Fade, 1, delay: shown ? 0 : 90);
            Motion.Follow(Motion.Grow);
        }
        _levelGlyph!.Text = glyph;
        _levelPct!.Text = text;
        Motion.Run(_levelFill!, WidthProperty, Motion.Settle, Math.Clamp(value, 0, 1) * TrackW);
        _levelLife.Stop();
        _levelLife.Start();
    }

    private bool _levelHooked;

    private void BuildLevel()
    {
        _levelGlyph = Glyph("", 17);
        _levelGlyph.Width = 24;
        var track = new Grid { Width = TrackW, Height = 6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = new SolidColorBrush(Color.FromArgb(0x33, 255, 255, 255)) });
        _levelFill = new Border { CornerRadius = new CornerRadius(3), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
        _levelFill.SetResourceReference(Border.BackgroundProperty, "Accent");
        track.Children.Add(_levelFill);
        _levelPct = new TextBlock { FontSize = 13, FontWeight = FontWeights.SemiBold, Width = 44, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Children = { _levelGlyph, track, _levelPct } };
        _content.Content = row;
    }

    private void HideLevel()
    {
        _levelLife.Stop();
        if (!_level || _open) return;
        _level = false;
        Motion.Run(_content, OpacityProperty, Motion.FadeFast, 0);
        Motion.Run(_shell, WidthProperty, Motion.Exit, PillW);
        Motion.Run(_shell, HeightProperty, Motion.Exit, PillH, then: () =>
        {
            if (_open || _level) return;
            var leave = Motion.Exit with { Ms = 180 };
            Motion.Run(_drop, TranslateTransform.YProperty, leave, -60, then: () => { if (!_open && !_level) { Hide(); _content.Content = null; } });
            Motion.Run(_shell, OpacityProperty, Motion.FadeFast with { Ms = 180 }, 0);
            Motion.Follow(leave);
        });
        Motion.Follow(Motion.Exit);
    }

    /// <summary>L'île reste tant que la souris est dessus (ou qu'un menu, un fichier glissé… la retient).</summary>
    private void WatchMouse()
    {
        if (!GetCursorPos(out var c)) return;
        var dpi = VisualTreeHelper.GetDpi(this);
        Rect r;
        try { r = new Rect(_shell.PointToScreen(new Point(0, 0)), _shell.PointToScreen(new Point(_shell.ActualWidth, _shell.ActualHeight))); }
        catch { return; }
        r.Inflate(30 * dpi.DpiScaleX, 30 * dpi.DpiScaleY);
        bool over = r.Contains(c.X, c.Y) || c.Y <= 2 && Math.Abs(c.X - (r.Left + r.Right) / 2) < r.Width / 2;
        bool busy = TestHold || _dragOver || _picker?.IsOpen == true || _shell.ContextMenu?.IsOpen == true || _menuOpen || IsKeyboardFocusWithin;
        if (over || busy) { _leftAt = DateTime.MaxValue; return; }
        if (_leftAt == DateTime.MaxValue) _leftAt = DateTime.Now;
        else if ((DateTime.Now - _leftAt).TotalMilliseconds > 380) Close_();
    }

    private bool _menuOpen;

    // ------------------------------------------------------------ contenu

    private ProgressBar? _progress;
    private TextBlock? _clock;

    private void Rebuild(bool animate)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(18, 14, 18, 16) };
        var parts = new List<FrameworkElement>();
        if (T.IslandMusic) parts.Add(MusicPart());
        if (T.IslandShelf) parts.Add(ShelfPart());
        if (T.IslandApps) parts.Add(AppsPart());
        if (parts.Count == 0) parts.Add(ClockPart());
        for (int i = 0; i < parts.Count; i++)
        {
            if (i > 0) row.Children.Add(new Border { Width = 1, Background = new SolidColorBrush(Color.FromArgb(0x24, 255, 255, 255)), Margin = new Thickness(16, 6, 16, 6) });
            row.Children.Add(parts[i]);
        }
        var settings = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 26, Height = 26, ToolTip = T("Personnaliser l'île"),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 8, 10, 0), Opacity = 0.55,
            Content = new TextBlock { Text = "", FontFamily = IconFont, FontSize = 12 },
        };
        settings.Click += (_, _) => { Close_(); SettingsWindow.Open(page: "Île et notifications"); };
        var grid = new Grid { Children = { row, settings } };
        _content.Content = grid;

        grid.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        _target = new Size(Math.Max(300, grid.DesiredSize.Width + 14), Math.Max(96, grid.DesiredSize.Height));
        if (animate && _open && _content.Opacity > 0.5)
        {
            Motion.Run(_shell, WidthProperty, Motion.Settle, _target.Width);
            Motion.Run(_shell, HeightProperty, Motion.Settle, _target.Height);
            Motion.Follow(Motion.Settle);
        }
    }

    private static TextBlock Caption(string text) => new() { Text = text.ToUpperInvariant(), FontSize = 10.5, FontWeight = FontWeights.SemiBold, Opacity = 0.5, Margin = new Thickness(2, 0, 0, 8) };

    private static TextBlock Glyph(string g, double size, double opacity = 1) => new()
    {
        Text = g, FontFamily = IconFont, FontSize = size, Opacity = opacity, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private static Button IconButton(string glyph, double size, Action onClick, string tip, bool filled = false)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = size, Height = size, ToolTip = tip,
            Content = new Border
            {
                Width = size, Height = size, CornerRadius = new CornerRadius(size / 2),
                Background = filled ? Brushes.White : Brushes.Transparent,
                Child = Glyph(glyph, size * 0.42),
            },
        };
        if (filled) ((TextBlock)((Border)b.Content).Child).Foreground = Brushes.Black;
        b.Click += (_, _) => onClick();
        return b;
    }

    // --- Musique ---

    private FrameworkElement MusicPart()
    {
        var panel = new StackPanel { Width = 286 };
        panel.Children.Add(Caption("En lecture"));
        if (NowPlaying.Title == null)
        {
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0),
                Children = { Glyph("", 22, 0.5), new TextBlock { Text = T("Rien en lecture"), FontSize = 14, Opacity = 0.6, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center } },
            });
            return panel;
        }
        var art = new Border
        {
            Width = 58, Height = 58, CornerRadius = new CornerRadius(12),
            Background = NowPlaying.Art != null ? new ImageBrush(NowPlaying.Art) { Stretch = Stretch.UniformToFill } : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            Child = NowPlaying.Art == null ? Glyph("", 22, 0.6) : null,
        };
        var info = new StackPanel { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Width = 216 };
        info.Children.Add(new TextBlock { Text = NowPlaying.Title, FontSize = 14.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        info.Children.Add(new TextBlock { Text = NowPlaying.Artist ?? "", FontSize = 12.5, Opacity = 0.65, TextTrimming = TextTrimming.CharacterEllipsis });
        var controls = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(-4, 4, 0, 0) };
        controls.Children.Add(IconButton("", 30, NowPlaying.Previous, "Précédent"));
        controls.Children.Add(IconButton(NowPlaying.Playing ? "" : "", 30, NowPlaying.Toggle, NowPlaying.Playing ? "Pause" : "Lecture", filled: true));
        controls.Children.Add(IconButton("", 30, NowPlaying.Next, "Suivant"));
        info.Children.Add(controls);
        panel.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { art, info } });
        if (NowPlaying.Duration > TimeSpan.FromSeconds(1))
        {
            _progress = new ProgressBar
            {
                Height = 3, Margin = new Thickness(0, 10, 0, 0), Minimum = 0, Maximum = NowPlaying.Duration.TotalSeconds,
                Value = NowPlaying.LivePosition.TotalSeconds, Foreground = Brushes.White, Background = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)), BorderThickness = new Thickness(0),
            };
            panel.Children.Add(_progress);
        }
        else _progress = null;
        return panel;
    }

    private void OnMusic() { if (_open && T.IslandMusic) Rebuild(animate: true); }

    /// <summary>Chaque seconde : la barre de lecture avance, l'heure tourne.</summary>
    private void UpdateLive()
    {
        if (_progress != null) _progress.Value = NowPlaying.LivePosition.TotalSeconds;
        if (_clock != null) _clock.Text = DateTime.Now.ToString("HH:mm");
    }

    private FrameworkElement ClockPart()
    {
        _clock = new TextBlock { Text = DateTime.Now.ToString("HH:mm"), FontSize = 30, FontWeight = FontWeights.Light, HorizontalAlignment = HorizontalAlignment.Center };
        return new StackPanel { Width = 220, Children = { _clock, new TextBlock { Text = T("Active la musique, l'étagère ou les raccourcis dans Personnaliser."), FontSize = 12, Opacity = 0.6, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center } } };
    }

    // --- Étagère à fichiers ---

    private Border? _shelfZone;

    private FrameworkElement ShelfPart()
    {
        S.IslandShelf.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p));
        var panel = new StackPanel { Width = 236 };
        var head = new DockPanel();
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, -6, 0, 0) };
        DockPanel.SetDock(tools, Dock.Right);
        if (S.IslandShelf.Count > 0)
        {
            var all = IconButton("", 24, () => { }, "Glisser tous les fichiers ailleurs");
            all.PreviewMouseMove += (_, e) => { if (e.LeftButton == MouseButtonState.Pressed) DragOut(all, S.IslandShelf.ToList()); };
            tools.Children.Add(all);
            tools.Children.Add(IconButton("", 24, () => { S.IslandShelf.Clear(); S.Save(); Rebuild(animate: true); }, "Vider l'étagère (les fichiers ne sont pas supprimés)"));
        }
        head.Children.Add(tools);
        head.Children.Add(Caption(S.IslandShelf.Count > 0 ? T("Étagère") + " · " + S.IslandShelf.Count : T("Étagère")));
        panel.Children.Add(head);

        FrameworkElement body;
        if (S.IslandShelf.Count == 0)
        {
            body = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    Glyph("", 20, 0.6),
                    new TextBlock { Text = T("Dépose des fichiers ici"), FontSize = 12.5, Opacity = 0.65, Margin = new Thickness(0, 4, 0, 0), HorizontalAlignment = HorizontalAlignment.Center },
                },
            };
        }
        else
        {
            var wrap = new WrapPanel();
            foreach (var path in S.IslandShelf.Take(8)) wrap.Children.Add(FileTile(path));
            if (S.IslandShelf.Count > 8) wrap.Children.Add(new TextBlock { Text = $"+{S.IslandShelf.Count - 8}", FontSize = 13, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(6, 0, 0, 0) });
            body = wrap;
        }
        _shelfZone = new Border
        {
            MinHeight = 62, CornerRadius = new CornerRadius(14), Padding = new Thickness(4),
            BorderThickness = new Thickness(1.2), BorderBrush = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)),
            Background = new SolidColorBrush(Color.FromArgb(0x10, 255, 255, 255)), Child = body,
        };
        panel.Children.Add(_shelfZone);
        return panel;
    }

    private FrameworkElement FileTile(string path)
    {
        var icon = Native.ShellIcons.FromParsingName(path, 64);
        var tile = new Border
        {
            Width = 54, Height = 54, CornerRadius = new CornerRadius(10), Margin = new Thickness(2), Background = Brushes.Transparent, Cursor = Cursors.Hand,
            ToolTip = Path.GetFileName(path.TrimEnd('\\')) + "\nGlisse-le où tu veux · double-clic pour ouvrir",
            Child = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new Image { Source = icon, Width = 30, Height = 30 },
                    new TextBlock { Text = Path.GetFileName(path.TrimEnd('\\')), FontSize = 10, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, Margin = new Thickness(2, 2, 2, 0), Opacity = 0.85 },
                },
            },
        };
        tile.MouseEnter += (_, _) => tile.Background = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255));
        tile.MouseLeave += (_, _) => tile.Background = Brushes.Transparent;
        Point? down = null;
        tile.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (e.ClickCount == 2) { try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); } catch (Exception ex) { App.Log(ex); } return; }
            down = e.GetPosition(tile);
        };
        tile.PreviewMouseMove += (_, e) =>
        {
            if (down is not Point p || e.LeftButton != MouseButtonState.Pressed) return;
            var now = e.GetPosition(tile);
            if (Math.Abs(now.X - p.X) < 4 && Math.Abs(now.Y - p.Y) < 4) return;
            down = null;
            DragOut(tile, new List<string> { path });
        };
        var menu = new ContextMenu();
        void Add(string header, Action a) { var m = new MenuItem { Header = header }; m.Click += (_, _) => a(); menu.Items.Add(m); }
        Add("Ouvrir", () => Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }));
        Add("Afficher dans l'Explorateur", () => Process.Start("explorer.exe", $"/select,\"{path}\""));
        Add("Retirer de l'étagère", () => { S.IslandShelf.Remove(path); S.Save(); Rebuild(animate: true); });
        menu.Opened += (_, _) => _menuOpen = true;
        menu.Closed += (_, _) => _menuOpen = false;
        tile.ContextMenu = menu;
        return tile;
    }

    /// <summary>
    /// Glisse des fichiers de l'étagère vers un dossier, le Bureau, un mail… Un fichier déplacé
    /// (il n'est plus à sa place) quitte l'étagère ; une copie l'y laisse.
    /// </summary>
    private void DragOut(DependencyObject source, List<string> paths)
    {
        var data = new DataObject(DataFormats.FileDrop, paths.ToArray());
        _dragOver = true; // l'île reste ouverte pendant le glisser
        try { DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        catch (Exception ex) { App.Log(ex); }
        finally { _dragOver = false; }
        int before = S.IslandShelf.Count;
        S.IslandShelf.RemoveAll(p => !File.Exists(p) && !Directory.Exists(p));
        if (S.IslandShelf.Count != before) { S.Save(); Rebuild(animate: true); }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        bool files = e.Data.GetDataPresent(DataFormats.FileDrop) && T.IslandShelf;
        e.Effects = files ? DragDropEffects.Link : DragDropEffects.None;
        e.Handled = true;
        _dragOver = files;
        if (files) { Open(); HighlightShelf(true); }
    }

    private void HighlightShelf(bool on)
    {
        if (_shelfZone == null) return;
        _shelfZone.BorderBrush = on ? (Brush)Application.Current.Resources["Accent"] : new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255));
        _shelfZone.Background = on ? (Brush)Application.Current.Resources["AccentSoft"] : new SolidColorBrush(Color.FromArgb(0x10, 255, 255, 255));
    }

    private void OnDrop(object sender, DragEventArgs e)
    {
        _dragOver = false;
        if (!T.IslandShelf || e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;
        foreach (var p in paths)
            if (!S.IslandShelf.Contains(p, StringComparer.OrdinalIgnoreCase)) S.IslandShelf.Add(p);
        S.Save();
        Rebuild(animate: true);
        e.Effects = DragDropEffects.Link; // les fichiers restent où ils sont : l'étagère ne garde que leur chemin
        e.Handled = true;
    }

    // --- Raccourcis d'applis ---

    private Popup? _picker;

    private FrameworkElement AppsPart()
    {
        var lib = App.Current.Library;
        var apps = S.IslandApps.Select(id => lib.AllApps.FirstOrDefault(a => a.Id == id)).OfType<AppItem>().ToList();
        var panel = new StackPanel();
        panel.Children.Add(Caption("Raccourcis"));
        var grid = new WrapPanel { MaxWidth = 4 * 52 };
        foreach (var a in apps)
        {
            var b = new Button
            {
                Style = (Style)Application.Current.Resources["Flat"], Width = 52, Height = 52, ToolTip = a.Name,
                Content = a.Icon != null ? new Image { Source = a.Icon, Width = 36, Height = 36 } : new TextBlock { Text = a.Initial, FontSize = 18, FontWeight = FontWeights.SemiBold },
            };
            b.Click += (_, _) => { Close_(); lib.Launch(a); };
            var menu = new ContextMenu();
            var remove = new MenuItem { Header = T("Retirer de l'île") };
            remove.Click += (_, _) => { S.IslandApps.Remove(a.Id); S.Save(); Rebuild(animate: true); };
            var left = new MenuItem { Header = T("Déplacer vers la gauche"), IsEnabled = S.IslandApps.IndexOf(a.Id) > 0 };
            left.Click += (_, _) => { int i = S.IslandApps.IndexOf(a.Id); S.IslandApps.RemoveAt(i); S.IslandApps.Insert(i - 1, a.Id); S.Save(); Rebuild(animate: false); };
            menu.Items.Add(left);
            menu.Items.Add(remove);
            menu.Opened += (_, _) => _menuOpen = true;
            menu.Closed += (_, _) => _menuOpen = false;
            b.ContextMenu = menu;
            grid.Children.Add(b);
        }
        var add = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 52, Height = 52, ToolTip = T("Ajouter un raccourci"),
            Content = new Border
            {
                Width = 36, Height = 36, CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(1.2),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)), Child = Glyph("", 13, 0.8),
            },
        };
        add.Click += (_, _) => OpenPicker(add);
        grid.Children.Add(add);
        panel.Children.Add(grid);
        return panel;
    }

    /// <summary>Petite liste (avec recherche) pour choisir une appli à ajouter à l'île.</summary>
    private void OpenPicker(UIElement anchor)
    {
        var lib = App.Current.Library;
        var search = new TextBox
        {
            Style = (Style)Application.Current.Resources["SearchBox"], FontSize = 14, Padding = new Thickness(10, 6, 10, 6),
            Background = new SolidColorBrush(Color.FromArgb(0x30, 0, 0, 0)),
        };
        var list = new StackPanel();
        void Fill()
        {
            list.Children.Clear();
            var q = search.Text.Trim();
            foreach (var a in lib.AllApps
                         .Where(a => !S.IslandApps.Contains(a.Id) && (q.Length == 0 || a.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))
                         .DistinctBy(a => a.Name, StringComparer.OrdinalIgnoreCase)
                         .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).Take(40))
            {
                var b = new Button
                {
                    Style = (Style)Application.Current.Resources["Flat"], HorizontalContentAlignment = HorizontalAlignment.Left, Height = 36,
                    Content = new StackPanel
                    {
                        Orientation = Orientation.Horizontal, Width = 250,
                        Children =
                        {
                            new Image { Source = a.Icon, Width = 22, Height = 22, Margin = new Thickness(8, 0, 10, 0) },
                            new TextBlock { Text = a.Name, FontSize = 13.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis },
                        },
                    },
                };
                b.Click += (_, _) => { S.IslandApps.Add(a.Id); S.Save(); _picker!.IsOpen = false; Rebuild(animate: true); };
                list.Children.Add(b);
            }
        }
        search.TextChanged += (_, _) => Fill();
        Fill();
        var body = new StackPanel
        {
            Width = 276, Margin = new Thickness(10),
            Children =
            {
                new Border { CornerRadius = new CornerRadius(12), Background = new SolidColorBrush(Color.FromArgb(0x38, 0, 0, 0)), Padding = new Thickness(4, 2, 4, 2), Child = search },
                new ScrollViewer { MaxHeight = 300, Margin = new Thickness(0, 8, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list },
            },
        };
        _picker = new Popup
        {
            AllowsTransparency = true, StaysOpen = false, Placement = PlacementMode.Bottom, PlacementTarget = anchor, PopupAnimation = Services.Theme.Flyout,
            Child = new Border
            {
                CornerRadius = new CornerRadius(Math.Min(18, 18 * Glass.Roundness)), Background = (Brush)Application.Current.Resources["PanelBack"],
                BorderBrush = (Brush)Application.Current.Resources["PanelEdge"], BorderThickness = new Thickness(1), Margin = new Thickness(0, 8, 0, 0), Child = body,
            },
        };
        _picker.Opened += (_, _) => { var h = (PresentationSource.FromVisual(_picker.Child) as HwndSource)?.Handle; if (h != null) SetForegroundWindow(h.Value); search.Focus(); };
        _picker.IsOpen = true;
    }
}
