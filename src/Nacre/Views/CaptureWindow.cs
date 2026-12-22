using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Nacre.Services;
using ShapePath = System.Windows.Shapes.Path;

namespace Nacre.Views;

/// <summary>
/// L'outil de capture (Impr écran, Windows + Maj + S) : l'écran est figé, on choisit une zone (glisser), une fenêtre (clic)
/// ou tout l'écran. La capture est copiée, enregistrée dans Images › Captures d'écran, et une vignette propose de l'annoter.
/// <para>La fenêtre est opaque (elle montre la photo de l'écran) : jamais <c>AllowsTransparency</c> sur une fenêtre de tout
/// l'écran, dessinée sans la carte graphique (voir CLAUDE.md).</para>
/// </summary>
public sealed class CaptureWindow : Window
{
    private enum Mode { Zone, Window }

    private static CaptureWindow? _open;
    private readonly BitmapSource _shot;
    private readonly PixRect _screen;
    private readonly List<PixRect> _windows;
    private readonly Canvas _stage = new();
    private readonly ShapePath _veil;
    private readonly RectangleGeometry _hole = new();
    private readonly Rectangle _frame;
    private readonly Border _size;
    private readonly Border _bar;
    private readonly Dictionary<Mode, RadioButton> _modes = new();
    private Mode _mode = Mode.Zone;
    private Point? _from;
    private PixRect _pick;
    private bool _done;

    /// <summary>Ouvre l'outil (rien si déjà ouvert).</summary>
    public static void Start()
    {
        if (_open != null) { _open.Activate(); return; }
        var shot = ScreenGrab.Shot();
        if (shot == null) return;
        _open = new CaptureWindow(shot, ScreenGrab.Screen, ScreenGrab.Windows());
        _open.Show();
        WindowOrder.Activate(new WindowInteropHelper(_open).Handle); // pour qu'Échap et Entrée arrivent bien ici
    }

    private CaptureWindow(BitmapSource shot, PixRect screen, List<PixRect> windows)
    {
        (_shot, _screen, _windows) = (shot, screen, windows);
        Title = T("Nacre — capture d'écran");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Left = 0;
        Top = 0;
        Width = SystemParameters.PrimaryScreenWidth;
        Height = SystemParameters.PrimaryScreenHeight;
        Cursor = Cursors.Cross;
        Background = new ImageBrush(shot) { Stretch = Stretch.Fill };
        SetResourceReference(FontFamilyProperty, "UiFont");
        Foreground = Brushes.White;

        // Voile sombre partout sauf sur la zone choisie
        _veil = new ShapePath
        {
            Fill = new SolidColorBrush(Color.FromArgb(0x70, 0, 0, 0)),
            Data = new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(new Rect(0, 0, Width, Height)), _hole),
            IsHitTestVisible = false,
        };
        _frame = new Rectangle { StrokeThickness = 2, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        _frame.SetResourceReference(Shape.StrokeProperty, "Accent");
        _size = new Border
        {
            CornerRadius = new CornerRadius(8), Padding = new Thickness(8, 3, 8, 3), Visibility = Visibility.Collapsed, IsHitTestVisible = false,
            Background = new SolidColorBrush(Color.FromArgb(0xCC, 0x10, 0x10, 0x14)),
            Child = new TextBlock { FontSize = 12 },
        };
        _stage.Children.Add(_veil);
        _stage.Children.Add(_frame);
        _stage.Children.Add(_size);

        _bar = Toolbar();
        var root = new Grid { Children = { _stage, _bar } };
        Content = root;

        MouseLeftButtonDown += OnDown;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
        MouseRightButtonUp += (_, _) => Finish(null);
        KeyDown += OnKey;
        Deactivated += (_, _) => Finish(null);
        Closed += (_, _) =>
        {
            if (_open == this) _open = null;
            Background = null; // la photo de tout l'écran (20 Mo en 3440 × 1440) ne doit pas attendre le prochain ménage
            Memory.TrimSoon();
        };
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            // Fenêtre outil : visible sur tous les bureaux, jamais dans Alt+Tab
            SetWindowLongPtr(h, -20, new IntPtr(GetWindowLongPtr(h, -20).ToInt64() | 0x80 /* WS_EX_TOOLWINDOW */));
        };
        Loaded += (_, _) =>
        {
            _veil.Opacity = 0;
            Motion.Run(_veil, OpacityProperty, Motion.FadeFast, 1);
            _bar.Opacity = 0;
            Motion.Run(_bar, OpacityProperty, Motion.Fade, 1);
            Motion.Run((TranslateTransform)_bar.RenderTransform, TranslateTransform.YProperty, Motion.Arrive, 0, from: -30);
            ShowHover(Mouse.GetPosition(this));
        };
    }

    private double Scale => _shot.PixelWidth / Math.Max(1, ActualWidth > 0 ? ActualWidth : Width);
    private (int x, int y) Px(Point p) => ((int)Math.Round(p.X * Scale), (int)Math.Round(p.Y * Scale));
    private Rect Dip(PixRect r) => new(r.X / Scale, r.Y / Scale, r.W / Scale, r.H / Scale);

    private Border Toolbar()
    {
        var chip = (Style)Application.Current.Resources["Chip"];
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        RadioButton ModeChip(Mode m, string glyph, string text)
        {
            var rb = new RadioButton { Style = chip, GroupName = "capture", IsChecked = m == _mode, Content = Labeled(glyph, text) };
            rb.Checked += (_, _) => { _mode = m; _from = null; ShowHover(Mouse.GetPosition(this)); };
            _modes[m] = rb;
            return rb;
        }
        row.Children.Add(ModeChip(Mode.Zone, "\uF407", T("Zone")));
        row.Children.Add(ModeChip(Mode.Window, "\uE737", T("Fenêtre")));
        // Même allure que les deux autres choix (le style « Chip » est fait pour des boutons à choix) : le cocher capture tout
        var full = new RadioButton { Style = chip, GroupName = "capture-full", Content = Labeled("\uE740", T("Écran entier")) };
        full.Checked += (_, _) => Finish(_screen);
        row.Children.Add(full);
        var cancel = new Button { Style = (Style)Application.Current.Resources["Flat"], Width = 30, Height = 30, ToolTip = T("Annuler (Échap)"), Margin = new Thickness(4, 0, 0, 0),
            Content = new TextBlock { Text = "\uE711", FontFamily = Icons, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
        cancel.Click += (_, _) => Finish(null);
        row.Children.Add(cancel);
        var hint = new TextBlock { Text = T("Glisse pour choisir une zone, ou clique sur une fenêtre. Entrée : tout l'écran. Échap : annuler."), FontSize = 11.5, Opacity = 0.6, Margin = new Thickness(4, 6, 4, 0), HorizontalAlignment = HorizontalAlignment.Center };
        var panel = Ui.Frame(new StackPanel { Children = { row, hint } });
        panel.Padding = new Thickness(12, 8, 12, 8);
        var holder = new Border
        {
            Child = panel, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 14 + BarWindow.ClearTop, 0, 0), Cursor = Cursors.Arrow, RenderTransform = new TranslateTransform(),
        };
        holder.MouseLeftButtonDown += (_, e) => e.Handled = false;
        return holder;
    }

    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private static StackPanel Labeled(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Children =
        {
            new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) },
            new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    private bool OverBar(MouseEventArgs e) => _bar.IsMouseOver;

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        if (OverBar(e)) return;
        _from = e.GetPosition(this);
        CaptureMouse();
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (_from is Point a && _mode == Mode.Zone && e.LeftButton == MouseButtonState.Pressed)
        {
            var (x1, y1) = Px(a);
            var (x2, y2) = Px(p);
            if (CaptureMath.IsClick(x1, y1, x2, y2)) return;
            Show(CaptureMath.FromDrag(x1, y1, x2, y2, _screen), sized: true);
            return;
        }
        if (!OverBar(e)) ShowHover(p);
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        ReleaseMouseCapture();
        if (_from is not Point a) return;
        _from = null;
        var (x1, y1) = Px(a);
        var (x2, y2) = Px(e.GetPosition(this));
        // Un clic (sans glisser) prend la fenêtre sous la souris, dans les deux modes
        if (_mode == Mode.Window || CaptureMath.IsClick(x1, y1, x2, y2)) Finish(CaptureMath.WindowAt(_windows, x2, y2, _screen));
        else Finish(CaptureMath.FromDrag(x1, y1, x2, y2, _screen));
    }

    /// <summary>Sans glisser : la fenêtre sous la souris est éclairée (ce qu'un clic prendrait).</summary>
    private void ShowHover(Point p)
    {
        if (_from != null) return;
        var (x, y) = Px(p);
        Show(CaptureMath.WindowAt(_windows, x, y, _screen), sized: false);
    }

    private void Show(PixRect r, bool sized)
    {
        // Survol : rien à refaire tant que la souris reste sur la même fenêtre
        if (r.IsEmpty || (r == _pick && !sized && _size.Visibility != Visibility.Visible && _frame.Visibility == Visibility.Visible)) return;
        _pick = r;
        var d = Dip(r);
        // La zone suit la souris tout de suite pendant un glisser ; elle glisse d'une fenêtre à l'autre au survol
        if (sized || _frame.Visibility != Visibility.Visible) _hole.Rect = d;
        else _hole.BeginAnimation(RectangleGeometry.RectProperty, new System.Windows.Media.Animation.RectAnimation(d, TimeSpan.FromMilliseconds(Math.Min(120, Motion.Time(Motion.Settle).TotalMilliseconds))) { EasingFunction = new System.Windows.Media.Animation.CubicEase() });
        if (sized) _hole.BeginAnimation(RectangleGeometry.RectProperty, null);
        _frame.Visibility = Visibility.Visible;
        Canvas.SetLeft(_frame, d.X - 1);
        Canvas.SetTop(_frame, d.Y - 1);
        _frame.Width = d.Width + 2;
        _frame.Height = d.Height + 2;
        _size.Visibility = sized ? Visibility.Visible : Visibility.Collapsed;
        if (sized)
        {
            ((TextBlock)_size.Child).Text = $"{r.W} × {r.H}";
            Canvas.SetLeft(_size, d.X);
            Canvas.SetTop(_size, d.Bottom + 6 > ActualHeight - 28 ? d.Y - 28 : d.Bottom + 6);
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Finish(null); break;
            case Key.Enter: Finish(_screen); break;
            case Key.Z: _modes[Mode.Zone].IsChecked = true; break;
            case Key.F: _modes[Mode.Window].IsChecked = true; break;
        }
    }

    /// <summary>Termine : null = annulé, sinon la zone (en pixels) à garder.</summary>
    private void Finish(PixRect? zone)
    {
        if (_done) return;
        _done = true;
        Close();
        if (zone is not PixRect z || z.IsEmpty) return;
        try
        {
            CaptureResult.Deliver(z == _screen ? _shot : Cut(_shot, new Int32Rect(z.X - _screen.X, z.Y - _screen.Y, z.W, z.H)));
        }
        catch (Exception ex) { App.Log(ex); }
    }

    /// <summary>Un morceau d'image à lui tout seul (un <see cref="CroppedBitmap"/> garderait la photo entière en mémoire).</summary>
    private static BitmapSource Cut(BitmapSource image, Int32Rect r)
    {
        int stride = r.Width * 4;
        var pixels = new byte[stride * r.Height];
        var src = image.Format.BitsPerPixel == 32 ? image : new FormatConvertedBitmap(image, PixelFormats.Bgr32, null, 0);
        src.CopyPixels(r, pixels, stride, 0);
        var cut = BitmapSource.Create(r.Width, r.Height, 96, 96, src.Format, null, pixels, stride);
        cut.Freeze();
        return cut;
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
}

/// <summary>Une capture terminée : copiée, enregistrée, puis présentée dans une vignette.</summary>
public static class CaptureResult
{
    /// <summary>Copie dans le presse-papiers, enregistre (sur un fil à part) et montre la vignette.</summary>
    public static void Deliver(BitmapSource image)
    {
        bool history = ClipboardHistory.ExpectOwnImage(); // l'historique reçoit le PNG ci-dessous : pas de relecture ni de 2e compression
        Copy(image);
        string? path = null;
        try
        {
            string dir = ScreenGrab.Folder();
            path = System.IO.Path.Combine(dir, CaptureMath.FileName(T("Capture d'écran"), DateTime.Now, f => File.Exists(System.IO.Path.Combine(dir, f))));
        }
        catch (Exception ex) { App.Log(ex); path = null; }
        string? target = path;
        Task.Run(() =>
        {
            try
            {
                var png = ScreenGrab.Png(image);
                if (history) ClipboardHistory.AddOwnImage(image, png);
                if (target != null) ScreenGrab.Save(png, target);
            }
            catch (Exception ex) { App.Log(ex); }
        });
        CaptureThumb.Show(image, path);
    }

    public static void Copy(BitmapSource image)
    {
        for (int i = 0; i < 5; i++)
        {
            try { Clipboard.SetImage(image); return; }
            catch (COMException) { Thread.Sleep(40); } // une autre appli lit le presse-papiers : on réessaie
        }
    }
}

/// <summary>La vignette en bas à droite après une capture : cliquer pour annoter, quelques secondes puis elle s'en va.</summary>
public sealed class CaptureThumb : Window
{
    private static CaptureThumb? _current;
    private readonly DispatcherTimer _life = new() { Interval = TimeSpan.FromSeconds(6) };
    private readonly TranslateTransform _slide = new();
    private bool _leaving;

    public static void Show(BitmapSource image, string? path)
    {
        _current?.Leave();
        _current = new CaptureThumb(image, path);
        _current.Show();
    }

    private CaptureThumb(BitmapSource image, string? path)
    {
        Title = T("Nacre — capture");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true; // petite fenêtre : sans souci
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        SetResourceReference(FontFamilyProperty, "UiFont");
        Foreground = Brushes.White;

        double max = 240, ratio = (double)image.PixelWidth / Math.Max(1, image.PixelHeight);
        double w = ratio >= 1.5 ? max : Math.Max(90, 160 * ratio), h = w / ratio;
        if (h > 160) { h = 160; w = h * ratio; }
        var pic = new Border
        {
            Width = w, Height = h, CornerRadius = new CornerRadius(8), Cursor = Cursors.Hand, ToolTip = T("Annoter la capture"),
            Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
            BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, 255, 255, 255)),
        };
        pic.MouseLeftButtonUp += (_, _) => { Leave(); CaptureEditor.Open(image, path); };

        var text = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        text.Children.Add(new TextBlock { Text = T("Capture copiée"), FontSize = 13, FontWeight = FontWeights.SemiBold });
        if (path != null) text.Children.Add(new TextBlock { Text = T("Enregistrée dans Captures d'écran"), FontSize = 11.5, Opacity = 0.65 });

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var edit = Ui.Button(T("Annoter"), primary: true);
        edit.Margin = new Thickness(0, 0, 6, 0);
        edit.Click += (_, _) => { Leave(); CaptureEditor.Open(image, path); };
        buttons.Children.Add(edit);
        if (path != null)
        {
            var folder = Ui.Button(T("Dossier"));
            folder.Margin = new Thickness(0, 0, 6, 0);
            folder.Click += (_, _) =>
            {
                Leave();
                try { Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{path}\"") { UseShellExecute = true }); } catch (Exception ex) { App.Log(ex); }
            };
            buttons.Children.Add(folder);
        }
        var close = Ui.Button("×");
        close.Margin = new Thickness(0);
        close.Click += (_, _) => Leave();
        buttons.Children.Add(close);

        var frame = Ui.Frame(new StackPanel { Children = { pic, text, buttons } });
        frame.Padding = new Thickness(12);
        frame.RenderTransform = _slide;
        Content = frame;

        _life.Tick += (_, _) => { if (!IsMouseOver) Leave(); };
        Closed += (_, _) => Memory.TrimSoon(); // rend l'image
        SourceInitialized += (_, _) =>
        {
            var hw = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(hw, -20, new IntPtr(GetWindowLongPtr(hw, -20).ToInt64() | 0x80 /* TOOLWINDOW */ | 0x08000000 /* NOACTIVATE */));
        };
        Loaded += (_, _) =>
        {
            var area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 8;
            Top = area.Bottom - BarWindow.ClearBottom - ActualHeight - 4;
            Motion.Run(_slide, TranslateTransform.XProperty, Motion.Arrive, 0, from: ActualWidth + 20);
            _life.Start();
        };
    }

    private void Leave()
    {
        if (_leaving) return;
        _leaving = true;
        _life.Stop();
        if (_current == this) _current = null;
        Motion.Run(_slide, TranslateTransform.XProperty, Motion.Exit, ActualWidth + 20, then: Close);
    }

    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
}
