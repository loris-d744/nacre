using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Le volet de l'historique du presse-papiers (Windows + V) : près du curseur de texte, une liste de ce qui a été copié,
/// une recherche, des épingles. Un clic ou Entrée colle l'élément dans la fenêtre où l'on écrivait.
/// </summary>
public sealed class ClipboardWindow : Window
{
    private static ClipboardWindow? _open;
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly IntPtr _target;
    private readonly TextBox _search = Ui.TextBox();
    private readonly StackPanel _list = new();
    private readonly ScrollViewer _scroll;
    private readonly Dictionary<ClipItem, BitmapSource> _thumbs = new();
    private readonly ScaleTransform _pop = new(1, 1);
    private readonly List<Action> _paint = new(); // redessine le fond d'une carte (choisie ou non)
    private const int Batch = 8; // de quoi remplir le volet ; la suite se fabrique en descendant
    private List<ClipItem> _shown = new();
    private int _selected;
    private bool _closing;

    public static void Toggle()
    {
        App.Trace("volet : " + (_open != null ? "fermer" : "ouvrir"));
        if (_open != null) { _open.Leave(giveBack: true); return; }
        _open = new ClipboardWindow(GetForegroundWindow());
        _open.Show();
        WindowOrder.Activate(new WindowInteropHelper(_open).Handle); // Windows refuse souvent le clavier à un simple Activate()
    }

    private ClipboardWindow(IntPtr target)
    {
        _target = target;
        Title = T("Nacre — presse-papiers");
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true; // petite fenêtre : sans souci
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = 400;
        SizeToContent = SizeToContent.Height;
        SetResourceReference(FontFamilyProperty, "UiFont");
        Foreground = Brushes.White;

        var clear = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], ToolTip = T("Effacer tout sauf les épingles"), Padding = new Thickness(8, 3, 8, 3),
            Content = new TextBlock { Text = T("Tout effacer"), FontSize = 12, Opacity = 0.75 },
        };
        clear.Click += (_, _) => ClipboardHistory.ClearUnpinned();
        var head = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
        DockPanel.SetDock(clear, Dock.Right);
        head.Children.Add(clear);
        head.Children.Add(new TextBlock { Text = T("Presse-papiers"), FontSize = 16, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });

        var placeholder = new TextBlock { Text = T("Rechercher…"), FontSize = 13, Opacity = 0.45, IsHitTestVisible = false, Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _search.TextChanged += (_, _) => { placeholder.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed; _selected = 0; _paint.Clear(); Fill(); _scroll.ScrollToTop(); };
        var searchBox = new Grid { Children = { _search, placeholder }, Margin = new Thickness(0, 0, 0, 10) };

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 430, Content = _list };
        _scroll.ScrollChanged += (_, _) => { if (_scroll.VerticalOffset + _scroll.ViewportHeight > _scroll.ExtentHeight - 200) Grow(_paint.Count + Batch); };
        var hint = new TextBlock
        {
            Text = T("Les épingles sont gardées après un redémarrage, le reste s'efface quand Nacre s'arrête. Les mots de passe ne sont jamais gardés."),
            FontSize = 11, Opacity = 0.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(2, 10, 2, 0),
        };
        var frame = Ui.Frame(new StackPanel { Children = { head, searchBox, _scroll, hint } });
        frame.Padding = new Thickness(16, 14, 16, 12);
        frame.RenderTransform = _pop;
        frame.RenderTransformOrigin = new Point(0.5, 0);
        Content = frame;

        ClipboardHistory.Changed += OnChanged;
        Closed += (_, _) => { ClipboardHistory.Changed -= OnChanged; _thumbs.Clear(); if (_open == this) _open = null; Memory.TrimSoon(); };
        Deactivated += (_, _) => { App.Trace("volet : perd la main"); Leave(giveBack: false); };
        Activated += (_, _) => App.Trace("volet : a la main");
        PreviewKeyDown += OnKey;
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            SetWindowLongPtr(h, -20, new IntPtr(GetWindowLongPtr(h, -20).ToInt64() | 0x80 /* WS_EX_TOOLWINDOW */));
        };
        Loaded += (_, _) =>
        {
            Place();
            _search.Focus();
            // Le temps du mouvement, le volet est une image toute faite (sinon son ombre est recalculée à chaque image)
            frame.CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX);
            Motion.Run(_pop, ScaleTransform.ScaleXProperty, Motion.Pop, 1, from: 0.94, then: () => { if (!_closing) frame.CacheMode = null; });
            Motion.Run(_pop, ScaleTransform.ScaleYProperty, Motion.Pop, 1, from: 0.94);
            Motion.Run(this, OpacityProperty, Motion.FadeFast, 1, from: 0);
        };
        Fill();
    }

    private void OnChanged() { if (!_closing) Fill(); }

    /// <summary>Sous le curseur de texte de la fenêtre où l'on écrivait, sinon sous la souris ; toujours dans l'écran.</summary>
    private void Place()
    {
        double scale = GetSystemMetrics(0) / Math.Max(1, SystemParameters.PrimaryScreenWidth);
        Point at;
        var info = new GUITHREADINFO { cbSize = Marshal.SizeOf<GUITHREADINFO>() };
        uint thread = GetWindowThreadProcessId(_target, out _);
        if (_target != IntPtr.Zero && GetGUIThreadInfo(thread, ref info) && info.hwndCaret != IntPtr.Zero && info.rcCaret.Bottom > info.rcCaret.Top)
        {
            var p = new POINT { X = info.rcCaret.Left, Y = info.rcCaret.Bottom };
            ClientToScreen(info.hwndCaret, ref p);
            at = new Point(p.X / scale, p.Y / scale + 6);
        }
        else
        {
            GetCursorPos(out var c);
            at = new Point(c.X / scale - Width / 2, c.Y / scale + 12);
        }
        var area = SystemParameters.WorkArea;
        double top = area.Top + BarWindow.ClearTop + 8, bottom = area.Bottom - BarWindow.ClearBottom - 8;
        Left = Math.Clamp(at.X, area.Left + 8, area.Right - ActualWidth - 8);
        Top = at.Y + ActualHeight > bottom ? Math.Max(top, at.Y - ActualHeight - 40) : Math.Max(top, at.Y);
    }

    private void Fill()
    {
        _shown = ClipboardHistory.List.Search(_search.Text);
        _selected = Math.Clamp(_selected, 0, Math.Max(0, _shown.Count - 1));
        int count = Math.Max(Math.Max(Batch, _selected + 2), _paint.Count);
        _list.Children.Clear();
        _paint.Clear();
        if (_shown.Count == 0)
        {
            _list.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, 26, 0, 26), HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "\uE77F", FontFamily = Icons, FontSize = 26, Opacity = 0.45, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = T(_search.Text.Length > 0 ? "Rien ne correspond" : "Rien de copié pour l'instant"), FontSize = 13, Opacity = 0.6, Margin = new Thickness(0, 8, 0, 0) },
                },
            });
            return;
        }
        Grow(count);
    }

    /// <summary>Fabrique les cartes jusqu'à <paramref name="count"/> (les premières suffisent presque toujours).</summary>
    private void Grow(int count)
    {
        for (int i = _paint.Count; i < Math.Min(count, _shown.Count); i++) _list.Children.Add(Card(_shown[i], i));
    }

    private Border Card(ClipItem item, int index)
    {
        FrameworkElement body = item.Kind switch
        {
            ClipKind.Image when item.Png != null => new Image
            {
                Source = _thumbs.TryGetValue(item, out var t) ? t : _thumbs[item] = ClipboardHistory.Decode(item.Png, 320),
                MaxHeight = 120, Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Left,
            },
            ClipKind.Files => FilesBody(item.Files ?? Array.Empty<string>()),
            _ => new TextBlock { Text = ClipRules.Preview(item.Text ?? ""), FontSize = 13, TextWrapping = TextWrapping.Wrap, MaxHeight = 58, TextTrimming = TextTrimming.CharacterEllipsis },
        };
        var (ageText, n) = ClipRules.Age(item.When, DateTime.Now);
        var meta = new TextBlock
        {
            FontSize = 11, Opacity = 0.5, Margin = new Thickness(0, 5, 0, 0),
            Text = (ageText.Length > 0 ? T(ageText, n) : item.When.ToString("d", L.Culture)) + (item.Kind == ClipKind.Image ? $" · {item.PixelWidth} × {item.PixelHeight}" : ""),
        };

        var pin = SmallButton(item.Pinned ? "\uE841" : "\uE718", item.Pinned ? T("Détacher") : T("Épingler"), () => ClipboardHistory.Pin(item, !item.Pinned));
        var remove = SmallButton("\uE74D", T("Retirer"), () => ClipboardHistory.Remove(item));
        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6, -4, -6, 0), Children = { pin, remove } };
        if (item.Pinned) ((TextBlock)((Button)actions.Children[0]).Content).Foreground = (Brush)Application.Current.Resources["Accent"];

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var left = new StackPanel { Children = { body, meta } };
        grid.Children.Add(left);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);

        var card = new Border { Padding = new Thickness(12, 10, 12, 9), Margin = new Thickness(0, 0, 0, 6), Child = grid, Cursor = Cursors.Hand };
        card.SetResourceReference(Border.CornerRadiusProperty, "ItemRadius");
        void Paint(bool hot)
        {
            actions.Opacity = hot || item.Pinned || index == _selected ? 1 : 0;
            if (index == _selected) card.SetResourceReference(Border.BackgroundProperty, "AccentSoft");
            else card.Background = new SolidColorBrush(Color.FromArgb((byte)(hot ? 0x2A : 0x16), 255, 255, 255));
        }
        Paint(false);
        _paint.Add(() => Paint(card.IsMouseOver));
        card.MouseEnter += (_, _) => Paint(true);
        card.MouseLeave += (_, _) => Paint(false);
        card.MouseLeftButtonUp += (_, e) => { if (e.OriginalSource is DependencyObject d && IsInside<Button>(d)) return; Choose(item); };
        return card;
    }

    private static bool IsInside<TParent>(DependencyObject d) where TParent : DependencyObject
    {
        for (var p = d; p != null; p = VisualTreeHelper.GetParent(p)) if (p is TParent) return true;
        return false;
    }

    private static FrameworkElement FilesBody(string[] files)
    {
        var panel = new StackPanel();
        foreach (var f in files.Take(3))
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1),
                Children =
                {
                    new TextBlock { Text = Directory.Exists(f) ? "\uE8B7" : "\uE7C3", FontFamily = Icons, FontSize = 13, Opacity = 0.75, Margin = new Thickness(0, 1, 8, 0) },
                    new TextBlock { Text = Path.GetFileName(f.TrimEnd('\\')) is { Length: > 0 } name ? name : f, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis },
                },
            });
        if (files.Length > 3) panel.Children.Add(new TextBlock { Text = T("et {0} de plus", files.Length - 3), FontSize = 12, Opacity = 0.6, Margin = new Thickness(21, 2, 0, 0) });
        return panel;
    }

    private static Button SmallButton(string glyph, string tip, Action onClick)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 26, Height = 26, ToolTip = tip,
            Content = new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape: Leave(giveBack: true); e.Handled = true; break;
            case Key.Down: Select(_selected + 1); e.Handled = true; break;
            case Key.Up: Select(_selected - 1); e.Handled = true; break;
            case Key.Enter when _shown.Count > 0: Choose(_shown[_selected]); e.Handled = true; break;
            case Key.Delete when _search.Text.Length == 0 && _shown.Count > 0: ClipboardHistory.Remove(_shown[_selected]); e.Handled = true; break;
        }
    }

    private void Select(int i)
    {
        if (_shown.Count == 0) return;
        int before = _selected;
        _selected = Math.Clamp(i, 0, _shown.Count - 1);
        if (before == _selected) return;
        Grow(_selected + 2);
        _paint[before]();
        _paint[_selected]();
        if (_list.Children[_selected] is FrameworkElement f) f.BringIntoView();
    }

    private void Choose(ClipItem item)
    {
        Leave(giveBack: false);
        ClipboardHistory.Paste(item, _target);
    }

    /// <summary>Ferme le volet ; <paramref name="giveBack"/> rend la main à la fenêtre où l'on écrivait.</summary>
    private void Leave(bool giveBack)
    {
        if (_closing) return;
        _closing = true;
        ((UIElement)Content).CacheMode = new BitmapCache(VisualTreeHelper.GetDpi(this).DpiScaleX);
        if (giveBack && _target != IntPtr.Zero) WindowOrder.Activate(_target);
        Motion.Run(this, OpacityProperty, Motion.FadeFast, 0, then: Close);
    }

    [StructLayout(LayoutKind.Sequential)] private struct RECT { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct POINT { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public int cbSize, flags;
        public IntPtr hwndActive, hwndFocus, hwndCapture, hwndMenuOwner, hwndMoveSize, hwndCaret;
        public RECT rcCaret;
    }
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(IntPtr h, ref POINT p);
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out POINT p);
    [DllImport("user32.dll")] private static extern int GetSystemMetrics(int i);
    [DllImport("user32.dll")] private static extern IntPtr GetWindowLongPtr(IntPtr h, int i);
    [DllImport("user32.dll")] private static extern IntPtr SetWindowLongPtr(IntPtr h, int i, IntPtr v);
}
