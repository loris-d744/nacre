using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Le volet des notifications : un menu flottant en verre liquide qui sort du coin en haut à droite
/// de l'écran (souris dans le coin ou cloche du petit dock), comme sur macOS.
/// La fenêtre est cachée (et ne coûte rien) quand le volet est rangé.
/// </summary>
public sealed class NotificationWindow : Window
{
    private const double PanelWidth = 384, Pad = 30;
    private readonly Grid _frame;
    private readonly StackPanel _list = new();
    private readonly TextBlock _count;
    private readonly ScrollViewer _scroll;
    private readonly TranslateTransform _move = new();
    private readonly ScaleTransform _scale = new(1, 1);
    private bool _open;

    public bool IsOpen => _open;

    public NotificationWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = true;
        SetResourceReference(FontFamilyProperty, "UiFont");
        Foreground = Brushes.White;
        Title = T("Nacre — notifications");

        var fr = L.Culture;
        var today = DateTime.Today.ToString("dddd d MMMM", fr);
        var title = new TextBlock { Text = T("Notifications"), FontSize = 19, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        _count = new TextBlock { FontSize = 13, Opacity = 0.6, Margin = new Thickness(8, 3, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        var date = new TextBlock { Text = char.ToUpper(today[0]) + today[1..], FontSize = 13, Opacity = 0.65, Margin = new Thickness(0, 2, 0, 0) };
        var clear = SmallButton("", "Tout effacer", Notifications.ClearAll);
        var gear = SmallButton("", "Réglages des notifications de Windows", () => { Close_(); ShellUi.Open("ms-settings:notifications"); });
        var head = new Grid { Margin = new Thickness(20, 18, 14, 10) };
        head.ColumnDefinitions.Add(new ColumnDefinition());
        head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        head.Children.Add(new StackPanel { Children = { new StackPanel { Orientation = Orientation.Horizontal, Children = { title, _count } }, date } });
        var tools = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Children = { clear, gear } };
        Grid.SetColumn(tools, 1);
        head.Children.Add(tools);

        _scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = _list, Padding = new Thickness(12, 0, 12, 14) };
        var body = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        body.Children.Add(head);
        body.Children.Add(_scroll);

        var glass = new Glass { CornerRadius = 26, Body = body };
        var shadow = new Border
        {
            CornerRadius = new CornerRadius(26 * Glass.Roundness), Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)),
            Effect = new DropShadowEffect { BlurRadius = 34, ShadowDepth = 8, Direction = 270, Opacity = 0.4 },
        };
        Glass.HollowShadow(shadow);
        _frame = new Grid
        {
            Width = PanelWidth, Margin = new Thickness(Pad), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right,
            Children = { shadow, glass }, RenderTransformOrigin = new Point(1, 0),
            RenderTransform = new TransformGroup { Children = { _scale, _move } },
        };
        Content = _frame;

        Deactivated += (_, _) => Close_();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { Close_(); e.Handled = true; } };
        Notifications.Changed += () => Dispatcher.BeginInvoke(() => { if (_open) Fill(); });
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW) & ~WS_EX_APPWINDOW));
        };
    }

    private Button SmallButton(string glyph, string tip, Action onClick)
    {
        var b = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 34, Height = 34, ToolTip = tip,
            Content = new TextBlock { Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 14 },
        };
        b.Click += (_, _) => onClick();
        return b;
    }

    public void Toggle() { if (_open) Close_(); else Open(); }

    private DateTime _closedAt;

    public void Open()
    {
        if (_open || (DateTime.Now - _closedAt).TotalMilliseconds < 300) return;
        _open = true;
        // Collé au coin en haut à droite de l'écran, même sur un écran ultra-large
        var area = SystemParameters.WorkArea;
        Width = PanelWidth + 2 * Pad;
        double inset = BarWindow.TopInset;
        Height = Math.Min(area.Height - (BarWindow.Reserve > 0 ? 0 : inset), 720 + 2 * Pad);
        Left = SystemParameters.PrimaryScreenWidth - Width + Pad - 12;
        Top = inset; // sous la barre si elle est en haut
        _frame.MaxHeight = Height - 2 * Pad + Pad - 4;
        _frame.Margin = new Thickness(Pad, 14, Pad, Pad);
        Fill();
        Show();
        Activate();
        Notifications.MarkSeen();

        // Glisse depuis le coin, avec un léger rebond
        Motion.Run(_move, TranslateTransform.YProperty, Motion.Arrive, 0, from: -40);
        Motion.Run(_move, TranslateTransform.XProperty, Motion.Arrive, 0, from: 30);
        Motion.Scale(_scale, Motion.Arrive, 1, from: 0.9);
        Motion.Run(_frame, OpacityProperty, Motion.FadeFast, 1, from: 0);
        Motion.Follow(Motion.Arrive);
    }

    public void Close_()
    {
        if (!_open) return;
        _open = false;
        _closedAt = DateTime.Now;
        var leave = Motion.Exit with { Ms = Motion.Fade.Ms };
        Motion.Run(_move, TranslateTransform.YProperty, leave, -24);
        Motion.Run(_move, TranslateTransform.XProperty, leave, 16);
        Motion.Scale(_scale, leave, 0.94);
        Motion.Run(_frame, OpacityProperty, Motion.Fade, 0, then: () => { if (!_open) { Hide(); _list.Children.Clear(); } });
        Motion.Follow(leave);
    }

    // ------------------------------------------------------------ contenu

    private void Fill()
    {
        _list.Children.Clear();
        var items = Notifications.Items;
        _count.Text = items.Count > 0 ? items.Count.ToString() : "";
        if (items.Count == 0)
        {
            _list.Children.Add(new StackPanel
            {
                Margin = new Thickness(0, 26, 0, 30), HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 30, Opacity = 0.45, HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock { Text = T("Aucune notification"), FontSize = 15, Opacity = 0.65, Margin = new Thickness(0, 10, 0, 0), HorizontalAlignment = HorizontalAlignment.Center },
                },
            });
        }
        // Regroupées par appli, la plus récente en premier
        foreach (var group in items.GroupBy(n => n.App))
        {
            _list.Children.Add(new TextBlock { Text = group.Key, FontSize = 12.5, FontWeight = FontWeights.SemiBold, Opacity = 0.6, Margin = new Thickness(8, 10, 0, 6) });
            foreach (var n in group.Take(8)) _list.Children.Add(Card(n));
        }
        if (!Notifications.WindowsAccess)
        {
            var hint = new TextBlock
            {
                Text = T("Les notifications des autres applis apparaissent ici si Windows autorise Nacre à les lire (Paramètres > Confidentialité > Notifications)."),
                FontSize = 12, Opacity = 0.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 14, 8, 0),
            };
            _list.Children.Add(hint);
        }
    }

    private FrameworkElement Card(NotificationItem n)
    {
        var icon = n.Icon != null
            ? (FrameworkElement)new Image { Source = n.Icon, Width = 30, Height = 30 }
            : new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(9), Background = (Brush)Application.Current.Resources["AccentSoft"],
                Child = new TextBlock { Text = n.Glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
        icon.VerticalAlignment = VerticalAlignment.Top;
        icon.Margin = new Thickness(0, 2, 12, 0);

        var text = new StackPanel();
        var top = new DockPanel();
        var time = new TextBlock { Text = Notifications.Ago(n.Time), FontSize = 12, Opacity = 0.55, Margin = new Thickness(8, 1, 0, 0) };
        DockPanel.SetDock(time, Dock.Right);
        top.Children.Add(time);
        top.Children.Add(new TextBlock { Text = n.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(top);
        if (!string.IsNullOrWhiteSpace(n.Body))
            text.Children.Add(new TextBlock { Text = n.Body, FontSize = 13, Opacity = 0.8, TextWrapping = TextWrapping.Wrap, MaxHeight = 56, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });

        var row = new DockPanel();
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);

        var close = SmallButton("", "Effacer", () => Notifications.Dismiss(n));
        close.Width = close.Height = 24;
        close.HorizontalAlignment = HorizontalAlignment.Right;
        close.VerticalAlignment = VerticalAlignment.Top;
        close.Margin = new Thickness(0, -8, -8, 0);
        close.Opacity = 0;

        var card = new Border
        {
            CornerRadius = new CornerRadius(16 * Glass.Roundness), Padding = new Thickness(14, 12, 14, 12), Margin = new Thickness(0, 0, 0, 8),
            Background = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x22, 255, 255, 255)), BorderThickness = new Thickness(1),
            Child = new Grid { Children = { row, close } },
        };
        card.MouseEnter += (_, _) => { Motion.Run(close, OpacityProperty, Motion.FadeFast, 1); card.Background = new SolidColorBrush(Color.FromArgb(0x2E, 255, 255, 255)); };
        card.MouseLeave += (_, _) => { Motion.Run(close, OpacityProperty, Motion.FadeFast, 0); card.Background = new SolidColorBrush(Color.FromArgb(0x1F, 255, 255, 255)); };
        return card;
    }
}
