using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Les bulles de notification : chaque nouvelle notification (d'une appli Windows ou de Nacre) glisse
/// en haut à droite de l'écran, en verre liquide comme le reste, puis repart toute seule au bout de quelques
/// secondes (elle attend tant que la souris est dessus). Clic : ouvre le volet des notifications.
/// </summary>
public sealed class ToastWindow : Window
{
    private const double CardWidth = 360, Pad = 24;
    private const int MaxShown = 3;
    private readonly StackPanel _stack = new();

    public ToastWindow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        ShowActivated = false;
        SizeToContent = SizeToContent.Height;
        Width = CardWidth + 2 * Pad;
        SetResourceReference(FontFamilyProperty, "UiFont");
        Foreground = Brushes.White;
        Title = T("Nacre — bulles");
        Content = _stack;
        _stack.Margin = new Thickness(Pad, Pad - 8, Pad, Pad);
        SourceInitialized += (_, _) =>
        {
            var h = new WindowInteropHelper(this).Handle;
            var ex = GetWindowLongPtr(h, GWL_EXSTYLE).ToInt64();
            SetWindowLongPtr(h, GWL_EXSTYLE, new IntPtr((ex | WS_EX_TOOLWINDOW | 0x08000000 /* NOACTIVATE */) & ~WS_EX_APPWINDOW));
        };
        SizeChanged += (_, _) => Glass.SyncFloating();
    }

    /// <summary>Montre une nouvelle notification (les plus anciennes partent s'il y en a trop).</summary>
    public void Push(NotificationItem n)
    {
        // Pas pendant un jeu ou une vidéo en plein écran
        if (FullScreen.Active) return;
        Left = SystemParameters.PrimaryScreenWidth - Width;
        Top = BarWindow.TopInset; // sous la barre si elle est en haut
        while (_stack.Children.Count >= MaxShown) _stack.Children.RemoveAt(_stack.Children.Count - 1);
        var card = Card(n);
        _stack.Children.Insert(0, card);
        if (!IsVisible) Show();

        // Arrivée : glisse depuis la droite, avec un léger rebond
        var move = (TranslateTransform)card.RenderTransform;
        Motion.Run(move, TranslateTransform.XProperty, Motion.Arrive, 0, from: CardWidth + Pad);
        Motion.Run(card, OpacityProperty, Motion.Fade, 1, from: 0);
        Motion.Follow(Motion.Arrive);

        // Départ automatique (attend tant que la souris est dessus)
        var life = new DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        life.Tick += (_, _) => { if (card.IsMouseOver) return; life.Stop(); Dismiss(card); };
        life.Start();
    }

    private void Dismiss(FrameworkElement card)
    {
        if (!_stack.Children.Contains(card) || card.Tag is "leaving") return;
        card.Tag = "leaving";
        var move = (TranslateTransform)card.RenderTransform;
        Motion.Run(move, TranslateTransform.XProperty, Motion.Exit, CardWidth + Pad, from: 0, then: () =>
        {
            _stack.Children.Remove(card);
            Glass.SyncFloating();
            if (_stack.Children.Count == 0) Hide();
        });
        Motion.Run(card, OpacityProperty, Motion.Fade with { Ms = Motion.Exit.Ms }, 0);
        Motion.Follow(Motion.Exit);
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
        var app = new TextBlock { Text = n.App, FontSize = 12, Opacity = 0.55, Margin = new Thickness(8, 1, 0, 0) };
        DockPanel.SetDock(app, Dock.Right);
        top.Children.Add(app);
        top.Children.Add(new TextBlock { Text = string.IsNullOrWhiteSpace(n.Title) ? n.App : n.Title, FontSize = 14, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(top);
        if (!string.IsNullOrWhiteSpace(n.Body))
            text.Children.Add(new TextBlock { Text = n.Body, FontSize = 13, Opacity = 0.82, TextWrapping = TextWrapping.Wrap, MaxHeight = 38, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) });

        var row = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
        DockPanel.SetDock(icon, Dock.Left);
        row.Children.Add(icon);
        row.Children.Add(text);

        var close = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 24, Height = 24, ToolTip = T("Effacer"), Opacity = 0,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 6, 6, 0),
            Content = new TextBlock { Text = "", FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = 11 },
        };

        var glass = new Glass { CornerRadius = 20, Body = new Grid { Children = { row, close } } };
        var shadow = new Border
        {
            CornerRadius = new CornerRadius(20 * Glass.Roundness), Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)),
            Effect = new DropShadowEffect { BlurRadius = 26, ShadowDepth = 6, Direction = 270, Opacity = 0.35 },
        };
        Glass.HollowShadow(shadow);
        var card = new Grid { Margin = new Thickness(0, 8, 0, 0), Cursor = Cursors.Hand, RenderTransform = new TranslateTransform(), Children = { shadow, glass } };
        card.MouseEnter += (_, _) => Motion.Run(close, OpacityProperty, Motion.FadeFast, 1);
        card.MouseLeave += (_, _) => Motion.Run(close, OpacityProperty, Motion.FadeFast, 0);
        close.Click += (_, e) => { e.Handled = true; Dismiss(card); };
        card.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject o && IsInside(o, close)) return;
            Dismiss(card);
            App.Current.OpenNotifications();
        };
        return card;
    }

    private static bool IsInside(DependencyObject o, DependencyObject parent)
    {
        for (var x = o; x != null; x = VisualTreeHelper.GetParent(x) ?? LogicalTreeHelper.GetParent(x))
            if (x == parent) return true;
        return false;
    }
}
