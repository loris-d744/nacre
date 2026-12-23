using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Voir un fichier en grand sans l'ouvrir (barre d'espace, comme sur Mac) : image, texte, son, vidéo, PDF (première page).
/// Les flèches passent au fichier d'à côté ; Espace ou Échap referme.
/// </summary>
internal sealed class QuickLook : Window
{
    private readonly FilesWindow _files;
    private readonly Border _back = new();
    private readonly Grid _stage = new() { Margin = new Thickness(18, 0, 18, 18), ClipToBounds = true };
    private readonly TextBlock _title = new() { FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _facts = new() { FontSize = 12, Opacity = 0.6, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 12, 0) };
    private MediaElement? _media;
    private DispatcherTimer? _tick;
    private FileEntry? _entry;
    private int _version;

    public QuickLook(FilesWindow files, FileEntry entry)
    {
        _files = files;
        Owner = files;
        Title = T("Aperçu");
        ShowInTaskbar = false;
        ResizeMode = ResizeMode.CanResize;
        MinWidth = 360; MinHeight = 260;
        var area = SystemParameters.WorkArea;
        (Width, Height) = (Math.Min(980, area.Width * 0.7), Math.Min(720, area.Height * 0.78));
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Foreground = (Brush)FindResource("TextMain");
        SetResourceReference(FontFamilyProperty, "UiFont");
        Background = Brushes.Transparent;
        WindowChrome.SetWindowChrome(this, new WindowChrome { CaptionHeight = 44, ResizeBorderThickness = new Thickness(6), GlassFrameThickness = new Thickness(-1), UseAeroCaptionButtons = false });

        var head = new DockPanel { Height = 44, Margin = new Thickness(18, 0, 8, 0) };
        var close = new Button { Style = (Style)FindResource("Flat"), Content = new TextBlock { Text = "\uE711", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 11 }, Width = 34, Height = 32, ToolTip = T("Fermer") };
        close.Click += (_, _) => Close();
        var open = new Button { Style = (Style)FindResource("Flat"), Content = new TextBlock { Text = T("Ouvrir"), FontSize = 13 }, Padding = new Thickness(12, 5, 12, 5), VerticalAlignment = VerticalAlignment.Center };
        open.SetResourceReference(BackgroundProperty, "AccentSoft");
        open.Click += (_, _) => { Close(); _files.OpenSelection(); };
        foreach (var b in new[] { close, open }) { WindowChrome.SetIsHitTestVisibleInChrome(b, true); DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); }
        DockPanel.SetDock(_facts, Dock.Right);
        head.Children.Add(_facts);
        head.Children.Add(_title);
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        Grid.SetRowSpan(_back, 2);
        Grid.SetRow(_stage, 1);
        root.Children.Add(_back); root.Children.Add(head); root.Children.Add(_stage);
        Content = root;
        _back.SetResourceReference(Border.BackgroundProperty, "PanelBack");

        PreviewKeyDown += (_, e) =>
        {
            int step = e.Key switch { Key.Left or Key.Up => -1, Key.Right or Key.Down => 1, _ => 0 };
            if (e.Key is Key.Space or Key.Escape) { e.Handled = true; Close(); }
            else if (e.Key == Key.Enter) { e.Handled = true; Close(); _files.OpenSelection(); }
            else if (step != 0 && !(Keyboard.FocusedElement is TextBox && e.Key is Key.Up or Key.Down)) { e.Handled = true; _files.LookNext(step); }
        };
        ContentRendered += (_, _) => { if (!Theme.NoAnimation) Motion.Run(_stage, OpacityProperty, Motion.Fade, 1, from: 0.2); };
        Show(entry);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var h = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(h).CompositionTarget.BackgroundColor = Colors.Transparent;
        FilesWindow.HideCaptionButtons(h);
        int on = 1, backdrop = Theme.Current.Clarity > 0 ? 3 : 1, corner = WindowFrames.CornerOf(Theme.Current.Roundness);
        DwmSetWindowAttribute(h, 20, ref on, sizeof(int));
        DwmSetWindowAttribute(h, 38, ref backdrop, sizeof(int));
        DwmSetWindowAttribute(h, 33, ref corner, sizeof(int));
    }

    /// <summary>La sélection a changé dans la fenêtre des fichiers.</summary>
    public void Follow(FileEntry? e) { if (e != null && e != _entry) Show(e); }

    protected override void OnClosed(EventArgs e) { base.OnClosed(e); _version++; StopMedia(); }

    private void StopMedia()
    {
        _tick?.Stop();
        _tick = null;
        if (_media == null) return;
        _media.Stop();
        _media.Close(); // rend le fichier : on peut aussitôt le renommer ou le supprimer
        _media = null;
    }

    private async void Show(FileEntry e)
    {
        int version = ++_version;
        _entry = e;
        StopMedia();
        _title.Text = e.Label;
        _facts.Text = e.IsFolder ? "" : FileRules.SizeText(e.Size);
        if (e.InZip) { e = await Zips.ForPreview(e); if (version != _version) return; }
        if (!e.IsFolder && !e.IsOnline && FileRules.IsMedia(e.Ext)) { ShowMedia(e, version); return; }
        if (!e.IsFolder && !e.IsOnline && FileRules.IsText(e.Ext))
        {
            string text = await Task.Run(() => FilesWindow.TextStart(e.Path, 200_000));
            if (version != _version) return;
            if (text.Length > 0) { ShowText(text); return; }
        }
        await ShowPicture(e, version);
    }

    private void Stage(params UIElement[] items) { _stage.Children.Clear(); foreach (var i in items) _stage.Children.Add(i); }

    private void ShowText(string text)
    {
        var box = new TextBox { Text = text, IsReadOnly = true, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Foreground, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13, TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Stage(box);
        box.Focus();
    }

    private async Task ShowPicture(FileEntry e, int version)
    {
        double k = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        var img = await FileThumbs.Large(e, (int)Math.Clamp(Math.Max(Width, Height) * k, 256, 2048));
        if (version != _version) return;
        var image = new Image { Source = img, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly };
        RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
        if (!e.IsFolder && FileRules.IsImage(e.Ext) || e.Ext == ".pdf") { Stage(image); return; }
        image.MaxHeight = 220;
        var under = new TextBlock { FontSize = 14, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, TextAlignment = TextAlignment.Center, Margin = new Thickness(0, 16, 0, 0), Text = e.IsOnline ? T("Pas encore téléchargé sur ce PC.") : FileView.TypeOf(e) };
        Stage(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { image, under } });
        if (!e.IsFolder || e.InZip || e.Path.Length == 0) return;
        int n = await Task.Run(() => { try { return Directory.EnumerateFileSystemEntries(e.Path, "*", new EnumerationOptions { IgnoreInaccessible = true }).Count(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return -1; } });
        if (version == _version && n >= 0) under.Text = FileRules.CountText(n);
    }

    private void ShowMedia(FileEntry e, int version)
    {
        var m = _media = new MediaElement { LoadedBehavior = MediaState.Manual, UnloadedBehavior = MediaState.Close, Stretch = Stretch.Uniform, Volume = 0.6 };
        var row = new DockPanel { VerticalAlignment = VerticalAlignment.Bottom, Height = 34 };
        bool playing = true;
        var play = new Button { Style = (Style)FindResource("Flat"), Width = 34, Height = 32, Content = new TextBlock { Text = "\uE769", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 14 }, ToolTip = T("Lecture ou pause") };
        play.Click += (_, _) => { playing = !playing; if (playing) m.Play(); else m.Pause(); ((TextBlock)play.Content).Text = playing ? "\uE769" : "\uE768"; };
        var at = new Slider { Style = (Style)FindResource("ThemeSlider"), Minimum = 0, Maximum = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 8, 0) };
        bool ours = false;
        at.ValueChanged += (_, _) => { if (!ours) m.Position = TimeSpan.FromSeconds(at.Value); };
        DockPanel.SetDock(play, Dock.Left);
        row.Children.Add(play); row.Children.Add(at);
        UIElement show = m;
        if (FileRules.IsSound(e.Ext))
        {
            var cover = new Image { MaxHeight = 240, StretchDirection = StretchDirection.DownOnly };
            _ = Cover();
            async Task Cover() { cover.Source = await FileThumbs.Large(e, 480); }
            m.Width = m.Height = 0;
            show = new Grid { Children = { m, cover } };
        }
        ((FrameworkElement)show).Margin = new Thickness(0, 0, 0, 42);
        Stage(show, row);
        // Format que Windows ne sait pas lire : sa miniature
        m.MediaFailed += (_, _) => { if (version == _version) { StopMedia(); _ = ShowPicture(e, version); } };
        m.MediaOpened += (_, _) => { if (m.NaturalDuration.HasTimeSpan) at.Maximum = Math.Max(0.1, m.NaturalDuration.TimeSpan.TotalSeconds); };
        m.MediaEnded += (_, _) => { m.Stop(); playing = false; ((TextBlock)play.Content).Text = "\uE768"; };
        _tick = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _tick.Tick += (_, _) => { if (!playing || Mouse.LeftButton == MouseButtonState.Pressed && at.IsMouseOver) return; ours = true; at.Value = m.Position.TotalSeconds; ours = false; };
        _tick.Start();
        m.Source = new Uri(e.Path);
        m.Play();
    }
}
