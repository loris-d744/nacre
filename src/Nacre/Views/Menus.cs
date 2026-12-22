using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Les menus clic droit de Nacre. Le dessin est dans <c>App.xaml</c> (il vaut pour <b>tous</b> les menus) ; ici, de quoi les
/// remplir de la même façon partout : <see cref="Add"/>, <see cref="Sub"/>, <see cref="Tile"/>, <see cref="Fill"/> (lignes qui
/// arrivent après coup), <see cref="Line"/>. L'apparition et le clavier sont branchés une fois pour toutes par <see cref="Init"/>.
/// </summary>
public static class Menus
{
    /// <summary>Un bouton de la rangée du haut (icône et petit nom), au lieu d'une ligne.</summary>
    public static readonly DependencyProperty IsTileProperty = DependencyProperty.RegisterAttached("IsTile", typeof(bool), typeof(Menus), new PropertyMetadata(false));
    public static bool GetIsTile(DependencyObject o) => (bool)o.GetValue(IsTileProperty);
    public static void SetIsTile(DependencyObject o, bool v) => o.SetValue(IsTileProperty, v);

    public static void Init()
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Opened((ContextMenu)s)));
        EventManager.RegisterClassHandler(typeof(MenuItem), MenuItem.SubmenuOpenedEvent, new RoutedEventHandler((s, e) => { if (e.OriginalSource == s) SubOpened((MenuItem)s); }));
    }

    // ------------------------------------------------------------ remplir

    /// <summary>Une ligne. Son texte en français est traduit ; pour un nom (fichier, appli), passer par <see cref="MenuMath.Plain"/>.</summary>
    /// <param name="keys">Le raccourci clavier, écrit à droite.</param>
    /// <param name="check">Une coche devant (null : rien).</param>
    public static MenuItem Add(this ItemsControl menu, string text, string? glyph, Action act, string? keys = null, bool enabled = true, bool? check = null)
    {
        var m = new MenuItem { Header = T(text), IsEnabled = enabled, InputGestureText = keys == null ? "" : T(keys), IsChecked = check == true };
        if (!string.IsNullOrEmpty(glyph)) m.Icon = BarWindow.GlyphText(glyph, 14);
        m.Click += (_, _) => { try { act(); } catch (Exception ex) { App.Log(ex); } };
        menu.Items.Add(m);
        return m;
    }

    /// <summary>Une ligne qui ouvre un sous-menu, à remplir ensuite.</summary>
    public static MenuItem Sub(this ItemsControl menu, string text, string? glyph)
    {
        var m = new MenuItem { Header = T(text) };
        if (!string.IsNullOrEmpty(glyph)) m.Icon = BarWindow.GlyphText(glyph, 14);
        menu.Items.Add(m);
        return m;
    }

    public static MenuItem Tile(this ItemsControl menu, string text, string glyph, Action act, string? keys, bool enabled = true)
    {
        var m = menu.Add(text, glyph, act, null, enabled);
        m.Icon = BarWindow.GlyphText(glyph, 17);
        m.ToolTip = keys == null ? null : $"{T(text)} ({T(keys)})";
        SetIsTile(m, true);
        m.Style = (Style)Application.Current.Resources["MenuTile"];
        return m;
    }

    /// <summary>Un trait, sauf au début ou après un autre.</summary>
    public static void Line(this ItemsControl menu) { if (menu.Items.Count > 0 && menu.Items[^1] is not Separator) menu.Items.Add(new Separator()); }

    /// <summary>Pas de trait tout en bas.</summary>
    public static T Done<T>(this T menu) where T : ItemsControl
    {
        while (menu.Items.Count > 0 && menu.Items[^1] is Separator) menu.Items.RemoveAt(menu.Items.Count - 1);
        return menu;
    }

    public static Image Picture(ImageSource? source) => new() { Source = source, Width = 16, Height = 16, Stretch = Stretch.Uniform };

    /// <summary>
    /// Un sous-menu dont les lignes sont cherchées au moment où il s'ouvre : « Chargement… » en attendant. Le menu
    /// principal s'affiche donc toujours tout de suite.
    /// </summary>
    public static void Fill(this MenuItem sub, Func<Task> load)
    {
        var wait = new MenuItem { Header = T("Chargement…"), IsEnabled = false };
        sub.Items.Add(wait);
        bool asked = false;
        sub.SubmenuOpened += async (_, e) =>
        {
            if (e.OriginalSource != sub || asked) return;
            asked = true;
            try { await load(); } catch (Exception ex) { App.Log(new InvalidOperationException("Sous-menu : " + ex.GetType().Name)); }
            bool here = wait.IsKeyboardFocusWithin || InputManager.Current.MostRecentInputDevice is KeyboardDevice;
            sub.Items.Remove(wait);
            if (sub.Items.Count == 0) sub.Items.Add(new MenuItem { Header = T("Rien ici"), IsEnabled = false });
            if (here && sub.IsSubmenuOpen) FocusFirst(sub);
        };
    }

    /// <summary>Appelle <paramref name="act"/> une fois, dès qu'on s'arrête sur cette ligne : son sous-menu s'ouvrira sans doute.</summary>
    public static void Soon(this MenuItem sub, Action act)
    {
        bool done = false;
        async void Check()
        {
            await Task.Delay(60); // pas pour une souris qui ne fait que passer
            if (done || !sub.IsHighlighted) return;
            done = true;
            act();
        }
        sub.MouseEnter += (_, _) => Check();
        sub.GotKeyboardFocus += (_, _) => Check();
    }

    /// <summary>Ouvre un menu à la souris ou, au clavier, à l'endroit donné de <paramref name="target"/>.</summary>
    public static void Show(this ContextMenu menu, UIElement target, Rect? at = null)
    {
        menu.PlacementTarget = target;
        if (at is { } r)
        {
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.PlacementRectangle = r;
        }
        else menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    /// <summary>
    /// La touche Menu, ou Maj + F10. À appeler quand une touche est enfoncée <b>et</b> relâchée : la touche Menu compte au
    /// relâchement, comme dans Windows (WPF referme un menu ouvert dès qu'on la relâche).
    /// </summary>
    public static bool IsMenuKey(KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        return key == Key.Apps && e.IsUp && Keyboard.Modifiers == ModifierKeys.None || key == Key.F10 && e.IsDown && Keyboard.Modifiers == ModifierKeys.Shift;
    }

    // ------------------------------------------------------------ ouverture

    private static void Opened(ContextMenu menu)
    {
        if (menu.Template?.FindName("Zoom", menu) is FrameworkElement root && PresentationSource.FromVisual(root) != null)
        {
            var at = root.PointToScreen(new Point());
            var end = root.PointToScreen(new Point(root.ActualWidth, root.ActualHeight));
            Native.NativeMethods.GetCursorPos(out var p);
            var (x, y) = MenuMath.Origin(at.X, at.Y, end.X - at.X, end.Y - at.Y, p.X, p.Y);
            Appear(root, x, y);
        }
        // Ouvert au clavier : la première ligne est déjà choisie
        if (InputManager.Current.MostRecentInputDevice is KeyboardDevice) menu.Dispatcher.BeginInvoke(DispatcherPriority.Input, () => FocusFirst(menu));
    }

    private static void SubOpened(MenuItem item)
    {
        if (item.Template?.FindName("Zoom", item) is FrameworkElement root) Appear(root, 0, 0);
    }

    private static void Appear(FrameworkElement root, double x, double y)
    {
        if (Theme.NoAnimation) { root.BeginAnimation(UIElement.OpacityProperty, null); root.RenderTransform = Transform.Identity; return; }
        Motion.Run(root, UIElement.OpacityProperty, Motion.FadeFast, 1, from: 0);
        if (Theme.NoSpring) return;
        var scale = new ScaleTransform(1, 1);
        root.RenderTransformOrigin = new Point(x, y);
        root.RenderTransform = scale;
        // Le temps du mouvement, le menu est une image toute faite (sinon son ombre est recalculée à chaque image)
        var still = new BitmapCache(VisualTreeHelper.GetDpi(root).DpiScaleX);
        root.CacheMode = still;
        Motion.Run(scale, ScaleTransform.ScaleXProperty, Motion.Settle, 1, from: 0.93, then: () => { if (root.CacheMode == still) root.CacheMode = null; });
        Motion.Run(scale, ScaleTransform.ScaleYProperty, Motion.Settle, 1, from: 0.93);
    }

    private static void FocusFirst(ItemsControl menu)
    {
        var rows = menu.Items.OfType<MenuItem>().Where(m => m.IsEnabled && m.IsVisible).ToList();
        (rows.FirstOrDefault(m => !GetIsTile(m)) ?? rows.FirstOrDefault())?.Focus();
    }
}

/// <summary>Le contenu d'un menu : une rangée de boutons de même largeur en haut (s'il y en a), puis les lignes.</summary>
public sealed class MenuPanel : Panel
{
    private double _tile, _row;

    private static bool IsTile(UIElement e) => Menus.GetIsTile(e);

    protected override Size MeasureOverride(Size room)
    {
        double widest = 0, rows = 0, height = 0;
        int n = 0;
        _row = 0;
        foreach (UIElement c in InternalChildren)
        {
            c.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            if (c.Visibility == Visibility.Collapsed) continue;
            if (IsTile(c)) { n++; widest = Math.Max(widest, c.DesiredSize.Width); _row = Math.Max(_row, c.DesiredSize.Height); }
            else { rows = Math.Max(rows, c.DesiredSize.Width); height += c.DesiredSize.Height; }
        }
        var (_, width) = MenuMath.Tiles(n, widest, rows);
        return new Size(width, height + _row);
    }

    protected override Size ArrangeOverride(Size size)
    {
        int n = InternalChildren.Cast<UIElement>().Count(c => IsTile(c) && c.Visibility != Visibility.Collapsed);
        _tile = n == 0 ? 0 : size.Width / n;
        double x = 0, y = _row;
        foreach (UIElement c in InternalChildren)
        {
            if (c.Visibility == Visibility.Collapsed) continue;
            if (IsTile(c)) { c.Arrange(new Rect(x, 0, _tile, _row)); x += _tile; }
            else { c.Arrange(new Rect(0, y, size.Width, c.DesiredSize.Height)); y += c.DesiredSize.Height; }
        }
        return size;
    }
}
