using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Nacre.Models;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Le panneau applis/jeux. Il naît exactement à la place du dock (qui est dans sa propre fenêtre),
/// puis se déplie avec un ressort. S'il y a des fenêtres ouvertes, le bureau passe devant elles
/// le temps du panneau, comme le Launchpad de macOS.
/// </summary>
public partial class DesktopWindow
{
    private bool _expanded;
    /// <summary>Le bureau est passé devant les fenêtres (panneau ouvert par-dessus des applis).</summary>
    private bool _onTop, _overApps;
    private int _expandId;

    private static readonly MotionStep ExpandStep = Motion.Grow with { Ms = 680, Damping = 6.5, Frequency = 9 };
    private static readonly MotionStep CollapseStep = Motion.Settle with { Ms = 560, Frequency = 10.5 };

    private void InitDock()
    {
        Glass.Backdrop = Wallpaper;
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(Image.SourceProperty, typeof(Image))
            .AddValueChanged(Wallpaper, (_, _) => Glass.ReadBackdrop(Wallpaper.Source));
        Glass.ReadBackdrop(Wallpaper.Source);
    }

    private void AppDock_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppItem a) Lib.SetInDock(a, !Lib.InDock(a));
    }

    private void Collapse_Click(object sender, RoutedEventArgs e) => Collapse();
    private void Scrim_Click(object sender, MouseButtonEventArgs e) { Collapse(); e.Handled = true; }

    public bool IsExpanded => _expanded;

    /// <summary>Le dock à l'écran, dans les coordonnées du bureau.</summary>
    private Rect DockRectHere()
    {
        if (App.Current.Bar is BarWindow bar && bar.IsLoaded)
        {
            var r = bar.DockScreenRect();
            return new Rect(Root.PointFromScreen(r.TopLeft), Root.PointFromScreen(r.BottomRight));
        }
        double w = 460, h = BarWindow.DockHeight;
        return new Rect((Root.ActualWidth - w) / 2, Root.ActualHeight - BarWindow.DockBottom - h, w, h);
    }

    public void Expand(bool focusSearch)
    {
        if (_expanded)
        {
            if (focusSearch) SearchBox.Focus();
            return;
        }
        _expanded = true;
        int id = ++_expandId;
        if (_editing) StopEditing();

        App.Current.Bar?.Reveal(instant: true);
        // Départ : la forme et la place exactes du dock
        var dock = DockRectHere();
        Shell.Margin = new Thickness(0, 0, 0, Math.Max(0, Root.ActualHeight - dock.Bottom));
        SetShellSize(dock.Width, dock.Height, animate: false);
        // Annule le fondu de la fermeture précédente (sinon il garde le panneau invisible)
        Shell.BeginAnimation(OpacityProperty, null);
        Shell.Opacity = 1;
        Shell.Visibility = Visibility.Visible;
        App.Current.Bar?.SetDockVisible(false, 120);

        // Arrivée : toute la largeur utile, de sous l'heure jusqu'en bas du dock
        double top = ClockPanel.TranslatePoint(new Point(0, ClockPanel.ActualHeight), Root).Y + 28;
        double w = Math.Min(1780, Body.ActualWidth);
        double h = Math.Max(420, dock.Bottom - top);
        PanelContent.Width = w;
        PanelContent.Height = h;
        FitHeader();
        PanelContent.Visibility = Visibility.Visible;
        PanelContent.IsHitTestVisible = true;
        Fade(PanelContent, 1, 260, delay: 140);

        // Des fenêtres sont ouvertes : le bureau passe devant elles, en fondu
        _overApps = WindowTracker.Enumerate().Any(w2 => !WindowTracker.IsMinimized(w2.hwnd));
        BringToFront(true);
        if (_overApps)
        {
            foreach (var layer in new UIElement[] { WallpaperHost, Shade, Body }) { layer.BeginAnimation(OpacityProperty, null); layer.Opacity = 0; }
            WidgetLayer.BeginAnimation(OpacityProperty, null);
            WidgetLayer.Opacity = 0;
            Fade(WallpaperHost, 1, 280);
            Fade(Shade, Services.Backdrops.Shade(Services.Theme.Current.Backdrop), 280);
            Fade(Body, 1, 280);
        }
        Scrim.Visibility = Visibility.Visible;
        Fade(Scrim, 1, 300);
        Fade(WidgetLayer, 0.25, 300);
        WidgetLayer.IsHitTestVisible = false;

        SetShellSize(w, h, animate: true, expanding: true);
        Refresh();
        if (focusSearch) Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { SearchBox.Focus(); SearchBox.CaretIndex = SearchBox.Text.Length; });
    }

    /// <summary>Écran étroit : le tri et les filtres passent sous les onglets plutôt que de les chevaucher.</summary>
    private void FitHeader()
    {
        double room = PanelContent.Width - 56;
        if (double.IsNaN(room)) return;
        var inf = new Size(double.PositiveInfinity, double.PositiveInfinity);
        TabsBox.Measure(inf);
        foreach (var c in new FrameworkElement[] { AppControls, GameControls })
        {
            // Largeur sur une seule ligne : la somme de ses éléments (mesurés un par un, même si la barre est masquée)
            double line = 0;
            foreach (var child in ((Panel)c).Children.OfType<FrameworkElement>())
            {
                child.Measure(inf);
                line += child.DesiredSize.Width; // marges comprises
            }
            bool below = TabsBox.DesiredSize.Width + line + 24 > room;
            Grid.SetRow(c, below ? 1 : 0);
            Grid.SetColumn(c, below ? 0 : 1);
            Grid.SetColumnSpan(c, below ? 2 : 1);
            c.HorizontalAlignment = below ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            c.Margin = new Thickness(0, below ? 10 : 0, 0, 0);
        }
    }

    public void Collapse()
    {
        if (!_expanded) return;
        _expanded = false;
        Memory.TrimSoon(6); // les images du panneau ne restent pas en mémoire pour rien
        int id = ++_expandId;
        Fade(PanelContent, 0, 110, then: () => { if (!_expanded) PanelContent.Visibility = Visibility.Collapsed; });
        PanelContent.IsHitTestVisible = false;
        Fade(Scrim, 0, 260, then: () => { if (!_expanded) Scrim.Visibility = Visibility.Collapsed; });
        WidgetLayer.IsHitTestVisible = true;
        if (_overApps)
        {
            // On repart derrière les fenêtres : tout s'efface sauf le panneau qui redevient le dock
            Fade(WallpaperHost, 0, 300, delay: 160);
            Fade(Shade, 0, 300, delay: 160);
            Fade(Body, 0, 300, delay: 160);
            Fade(WidgetLayer, 0, 200);
        }
        else Fade(WidgetLayer, 1, 300);

        var dock = DockRectHere();
        SetShellSize(dock.Width, dock.Height, animate: true, expanding: false);
        // Mode Barre : pas de dock où se poser, le panneau s'efface en rétrécissant (sinon un « dock » vide reste au-dessus de la barre)
        bool bar = BarWindow.IsBarMode;
        if (bar) Fade(Shell, 0, 220, delay: 60, then: () => { if (!_expanded) Shell.Visibility = Visibility.Collapsed; });
        if (SearchBox.Text.Length > 0) SearchBox.Clear();

        // Une fois revenu à la taille du dock : le vrai dock réapparaît, le bureau retourne derrière
        var done = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(Math.Max(20, Motion.Time(CollapseStep).TotalMilliseconds - 60)) };
        done.Tick += (_, _) =>
        {
            done.Stop();
            if (_expanded || id != _expandId) return;
            App.Current.Bar?.SetDockVisible(true, 90);
            if (!bar) Fade(Shell, 0, 120, then: () => { if (!_expanded) Shell.Visibility = Visibility.Collapsed; });
            BringToFront(false);
            if (_overApps)
            {
                WallpaperHost.BeginAnimation(OpacityProperty, null);
                ShowWallpaperImage(_live != true);
                Shade.BeginAnimation(OpacityProperty, null);
                Shade.Opacity = Services.Backdrops.Shade(Services.Theme.Current.Backdrop);
                Body.BeginAnimation(OpacityProperty, null);
                Body.Opacity = 1;
                WidgetLayer.BeginAnimation(OpacityProperty, null);
                WidgetLayer.Opacity = 1;
                _overApps = false;
            }
        };
        done.Start();
    }

    /// <summary>Le bureau passe devant les fenêtres (panneau ouvert) ou retourne tout au fond.</summary>
    private void BringToFront(bool front)
    {
        if (_hwnd == IntPtr.Zero) return;
        _onTop = front;
        if (front)
        {
            PutInFront(_hwnd, activate: true);
            Activate();
            SetForegroundWindow(_hwnd);
        }
        else
        {
            SetWindowPos(_hwnd, HWND_NOTOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            SetWindowPos(_hwnd, HWND_BOTTOM, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
        }
    }

    private void SetShellSize(double w, double h, bool animate, bool expanding = false)
    {
        if (!animate)
        {
            Shell.BeginAnimation(WidthProperty, null);
            Shell.BeginAnimation(HeightProperty, null);
            Shell.Width = w;
            Shell.Height = h;
            return;
        }
        // Le ressort : la largeur part un peu avant la hauteur, ce qui donne un mouvement plus organique.
        var step = expanding ? ExpandStep : CollapseStep;
        Motion.Run(Shell, WidthProperty, step, w);
        Motion.Run(Shell, HeightProperty, step, h, delay: expanding ? 40 : 0);
    }

    private static void Fade(UIElement el, double to, int ms, int delay = 0, Action? then = null) =>
        Motion.Run(el, OpacityProperty, Motion.Fade with { Ms = ms }, to, delay: delay, then: then);
}
