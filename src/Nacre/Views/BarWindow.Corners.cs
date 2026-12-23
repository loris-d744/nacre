using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// Les deux petits docks de part et d'autre du dock principal :
/// à gauche la corbeille et l'alimentation, à droite les icônes cachées, la langue du clavier, le réseau et le son
/// (comme le coin en bas à droite de Windows). Un clic ouvre un petit volet en verre au-dessus.
/// </summary>
public partial class BarWindow
{
    private BarElements _elements = null!;
    private readonly DispatcherTimer _cornerTimer = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private int _cornerTick;

    private Popup? _flyout;
    private string? _flyoutKind, _closedKind;
    private DateTime _closedAt;

    /// <summary>Largeur prise par un petit dock et sa marge (le dock principal ne déborde pas dessus).</summary>
    /// <summary>Les petits docks sont 25 % plus petits que le dock principal.</summary>
    private const double CornerScale = 0.75;

    /// <summary>Écart entre le bord de l'écran et un petit dock : un peu en dehors de la zone centrale.</summary>
    private static double CornerMargin => Math.Max(12, SafeArea.Side() - 140);

    private double CornerReserve => Math.Max(LeftDock.ActualWidth, RightDock.ActualWidth) * CornerScale + CornerMargin + 12;

    private void BuildCorners()
    {
        _elements = new BarElements(this);
        Closed += (_, _) => _elements.Dispose();
        // Les mini-widgets de la barre : leurs réglages sont recopiés dans la disposition à chaque enregistrement
        Nacre.Services.Settings.Saving += SyncBarWidgets;
        // Arrêtés avant de se désabonner : la note enregistre son dernier texte en s'arrêtant, il doit encore être recopié
        Closed += (_, _) => { DisposeBarWidgets(); Nacre.Services.Settings.Saving -= SyncBarWidgets; };
        // --- À droite : icônes cachées, langue, réseau, son, puis la cloche tout à droite ---
        foreach (var t in new[] { BarTypes.Tray, BarTypes.Lang, BarTypes.Network, BarTypes.Sound, BarTypes.Bell })
            RightContent.Children.Add(_elements.Create(t, IconSize));
        // --- À gauche : corbeille et alimentation ---
        foreach (var t in new[] { BarTypes.Bin, BarTypes.Power })
            LeftContent.Children.Add(_elements.Create(t, IconSize));

        UpdateCorners();
        _cornerTimer.Tick += (_, _) => UpdateCorners();
        _cornerTimer.Start();
        // La taille des petits docks change le dock principal (il ne doit pas déborder dessus)
        LeftDock.SizeChanged += (_, _) => { _targetWidth = -1; if (IsLoaded) ResizeShell(); };
        RightDock.SizeChanged += (_, _) => { _targetWidth = -1; if (IsLoaded) ResizeShell(); };
    }

    /// <summary>Taille et arrondi selon l'onglet « Personnaliser ».</summary>
    private void ApplyCornerTheme()
    {
        foreach (var g in new[] { LeftDock, RightDock }) g.Height = DockHeight;
        LeftDock.Margin = new Thickness(CornerMargin, 0, 0, DockBottom);
        RightDock.Margin = new Thickness(0, 0, CornerMargin, DockBottom);
        LeftShadow.CornerRadius = RightShadow.CornerRadius = new CornerRadius(30 * Glass.Roundness);
        // Les éléments de la barre ont leur propre taille (ApplyBarTheme)
        _elements.ApplySize(IconSize, Glass.Roundness, el => !_barElements.Contains(el));
    }

    // ------------------------------------------------------------ mise à jour (toutes les 0,5 s)

    private void UpdateCorners()
    {
        _elements.Update();
        // Le flou de Windows reste juste sous le dock (une fenêtre a pu se glisser entre les deux)
        if (_cornerTick++ % 4 == 0) Glass.SyncFloating(restack: true);
    }

    // ------------------------------------------------------------ petits boutons

    internal static TextBlock GlyphText(string glyph, double size) => new()
    {
        Text = glyph, FontFamily = (FontFamily)Application.Current.Resources["IconFont"], FontSize = size, Foreground = Ink.Full,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    internal MenuItem MenuEntry(string header, string glyph, Action action, bool enabled = true)
    {
        var m = new MenuItem { Header = header, IsEnabled = enabled, Icon = GlyphText(glyph, 14) };
        m.Click += (_, _) => { try { action(); } catch (Exception ex) { App.Log(ex); } };
        return m;
    }

    // ------------------------------------------------------------ volets en verre au-dessus du petit dock

    /// <summary>Ouvre (ou referme) un volet. <paramref name="make"/> donne le contenu et ce qu'il faut faire à la fermeture.</summary>
    internal void ToggleFlyout(string kind, Func<(FrameworkElement body, Action? closed)> make, FrameworkElement? anchor = null)
    {
        if (_flyout?.IsOpen == true)
        {
            bool same = _flyoutKind == kind;
            _flyout.IsOpen = false;
            if (same) return;
        }
        // Le clic qui vient de refermer ce volet (clic en dehors) ne doit pas le rouvrir aussitôt
        if (_closedKind == kind && (DateTime.Now - _closedAt).TotalMilliseconds < 350) return;
        OpenFlyout(kind, make, anchor);
    }

    internal void CloseFlyout() { if (_flyout != null) _flyout.IsOpen = false; }

    internal IntPtr Hwnd => _hwnd;

    private Popup OpenFlyout(string kind, Func<(FrameworkElement body, Action? closed)> make, FrameworkElement? anchor)
    {
        var (body, closed) = make();
        var glass = new Glass { CornerRadius = 26, Body = body };
        var shadow = new Border
        {
            CornerRadius = new CornerRadius(26 * Glass.Roundness), Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)),
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Direction = 270, Opacity = 0.35 },
        };
        const double pad = 30; // place pour l'ombre autour du verre
        var frame = new Grid { Margin = new Thickness(pad), Children = { shadow, glass } };
        Glass.HollowShadow(shadow);
        frame.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

        // Un bouton d'un petit dock : le volet s'aligne sur le dock ; ailleurs (barre), il se centre sur le bouton
        var dock = anchor != null && anchor.IsDescendantOf(LeftDock) ? LeftDock : RightDock;
        bool inCorner = anchor == null || anchor.IsDescendantOf(LeftDock) || anchor.IsDescendantOf(RightDock);
        var p = new Popup
        {
            AllowsTransparency = true, StaysOpen = false, PopupAnimation = Services.Theme.Flyout,
            // Position calculée à l'écran : le petit dock est réduit, un décalage relatif serait réduit avec lui
            Placement = PlacementMode.Absolute, Child = frame,
        };
        // Aligné sur le bord extérieur du petit dock, 14 px au-dessus (recalculé si le contenu change de taille)
        void Position()
        {
            var dpi = VisualTreeHelper.GetDpi(this);
            if (!inCorner)
            {
                // Centré sur le bouton, au-dessus (ou en dessous si la barre est en haut de l'écran), sans sortir de l'écran
                var atl = anchor!.PointToScreen(new Point(0, 0));
                var abr = anchor.PointToScreen(new Point(anchor.ActualWidth, anchor.ActualHeight));
                double aleft = atl.X / dpi.DpiScaleX, aright = abr.X / dpi.DpiScaleX, atop = atl.Y / dpi.DpiScaleY, abottom = abr.Y / dpi.DpiScaleY;
                // Un bouton de la barre : le volet se cale sur le bord de la barre, pas sur celui du bouton
                if (anchor.IsDescendantOf(BarRoot))
                {
                    var bar = BarScreenRect();
                    (atop, abottom) = (bar.Top / dpi.DpiScaleY, bar.Bottom / dpi.DpiScaleY);
                }
                double w = frame.DesiredSize.Width, h = frame.DesiredSize.Height;
                double x = (aleft + aright) / 2 - w / 2;
                p.HorizontalOffset = Math.Clamp(x, -pad + 4, Math.Max(-pad + 4, SystemParameters.PrimaryScreenWidth - w + pad - 4));
                p.VerticalOffset = (atop + abottom) / 2 < SystemParameters.PrimaryScreenHeight / 2 ? abottom + 14 : atop - h + 2 * pad - 14; // le verre s'arrête à 14 px du bord de la barre (vérifié à l'écran)
                return;
            }
            var tl = dock.PointToScreen(new Point(0, 0));
            var br = dock.PointToScreen(new Point(dock.ActualWidth, dock.ActualHeight));
            double left = tl.X / dpi.DpiScaleX, right = br.X / dpi.DpiScaleX, top = tl.Y / dpi.DpiScaleY;
            p.HorizontalOffset = dock == RightDock ? right - frame.DesiredSize.Width + 2 * pad : left;
            p.VerticalOffset = top - frame.DesiredSize.Height + 2 * pad - 14;
        }
        Position();
        frame.SizeChanged += (_, _) => Position();
        p.Closed += (_, _) =>
        {
            _closedKind = kind;
            _closedAt = DateTime.Now;
            if (_flyout == p) { _flyout = null; _flyoutKind = null; }
            closed?.Invoke();
        };
        _flyout = p;
        _flyoutKind = kind;
        p.IsOpen = true;
        return p;
    }

    /// <summary>Le contenu d'un widget (son, réseau, icônes cachées) dans un volet, tenu à jour.</summary>
    internal static FrameworkElement WidgetBody(Widget w, double width, double height, double padding = 20)
    {
        // Largeur ou hauteur « NaN » : le volet prend la taille de son contenu
        var box = new Border { Width = width, Height = height, Padding = new Thickness(padding) };
        void Fill() { try { box.Child = w.Build(); } catch (Exception ex) { App.Log(ex); } }
        Fill();
        Action refill = Fill;
        w.ContentChanged += refill;
        box.Unloaded += (_, _) => w.ContentChanged -= refill;
        box.Loaded += (_, _) => { w.ContentChanged -= refill; w.ContentChanged += refill; };
        return box;
    }

    // ------------------------------------------------------------ langue du clavier

    [DllImport("user32.dll")] private static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] private static extern int GetKeyboardLayoutList(int count, [Out] IntPtr[]? list);
    private const int WM_INPUTLANGCHANGEREQUEST = 0x0050;

    /// <summary>La disposition du clavier de la fenêtre où l'on tape (pas celle de Nacre).</summary>
    internal IntPtr CurrentLayout()
    {
        var target = _lastForeground != IntPtr.Zero && IsWindow(_lastForeground) ? _lastForeground : GetForegroundWindow();
        uint thread = target == IntPtr.Zero ? 0 : GetWindowThreadProcessId(target, out _);
        return GetKeyboardLayout(thread);
    }

    private static CultureInfo? CultureOf(IntPtr hkl)
    {
        try { return new CultureInfo((int)((long)hkl & 0xFFFF)); } catch { return null; }
    }

    internal static string LangCode(IntPtr hkl) => CultureOf(hkl)?.ThreeLetterWindowsLanguageName is { Length: > 0 } c ? c.ToUpperInvariant() : "?";

    internal static string LangName(IntPtr hkl)
    {
        var n = CultureOf(hkl)?.NativeName ?? "Inconnue";
        return n.Length > 0 ? char.ToUpper(n[0]) + n[1..] : n;
    }

    private static IntPtr[] Layouts()
    {
        int n = GetKeyboardLayoutList(0, null);
        var list = new IntPtr[Math.Max(0, n)];
        if (n > 0) GetKeyboardLayoutList(n, list);
        return list;
    }

    internal FrameworkElement LanguageBody()
    {
        var current = CurrentLayout();
        var panel = new StackPanel { Width = 300, Margin = new Thickness(14) };
        panel.Children.Add(new TextBlock { Text = T("Langue du clavier"), FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ink.A(0xB3), Margin = new Thickness(6, 0, 0, 8) });
        foreach (var hkl in Layouts())
        {
            bool on = hkl == current;
            var row = new DockPanel { Margin = new Thickness(12, 0, 12, 0) };
            var code = new TextBlock { Text = LangCode(hkl), FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink.Full, Width = 44, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(code, Dock.Left);
            row.Children.Add(code);
            row.Children.Add(new TextBlock { Text = LangName(hkl), FontSize = 14, Foreground = Ink.Full, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis });
            var b = new Button
            {
                Style = (Style)FindResource("Flat"), Height = 40, HorizontalContentAlignment = HorizontalAlignment.Stretch, Margin = new Thickness(0, 0, 0, 2),
                Content = new Border { Width = 300, Height = 40, CornerRadius = new CornerRadius(12), Background = on ? (Brush)FindResource("AccentSoft") : Brushes.Transparent, Child = row },
            };
            var target = hkl;
            b.Click += (_, _) =>
            {
                // On demande à la fenêtre où l'on tape de changer de clavier, puis on lui rend la main
                if (_lastForeground != IntPtr.Zero && IsWindow(_lastForeground))
                {
                    PostMessage(_lastForeground, WM_INPUTLANGCHANGEREQUEST, IntPtr.Zero, target);
                    SetForegroundWindow(_lastForeground);
                }
                if (_flyout != null) _flyout.IsOpen = false;
                UpdateCorners();
            };
            panel.Children.Add(b);
        }
        var more = ShellUi.Pill("", "Langues et claviers…", () => { if (_flyout != null) _flyout.IsOpen = false; ShellUi.Open("ms-settings:regionlanguage"); });
        more.Margin = new Thickness(6, 10, 0, 0);
        more.HorizontalAlignment = HorizontalAlignment.Left;
        panel.Children.Add(more);
        return panel;
    }

    // ------------------------------------------------------------ corbeille

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint PrivateExtractIcons(string file, int index, int cx, int cy, IntPtr[] icons, uint[]? ids, uint count, uint flags);

    /// <summary>
    /// L'icône de la corbeille (pleine ou vide) en grand format : celle que Windows utilise,
    /// y compris une icône personnalisée par l'utilisateur.
    /// </summary>
    public static ImageSource? BinIcon(bool full)
    {
        string spec = @"%SystemRoot%\System32\imageres.dll," + (full ? "-54" : "-55");
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\DefaultIcon");
            if (k?.GetValue(full ? "full" : "empty") is string s && s.Contains(',')) spec = s;
        }
        catch { }
        int comma = spec.LastIndexOf(',');
        string file = Environment.ExpandEnvironmentVariables(spec[..comma].Trim('"', ' '));
        if (!int.TryParse(spec[(comma + 1)..], out int index)) index = 0;

        var icons = new IntPtr[1];
        if (PrivateExtractIcons(file, index, 256, 256, icons, null, 1, 0) == 0 || icons[0] == IntPtr.Zero) return null;
        try { return Native.ShellIcons.Shrink(Native.ShellIcons.FromHIcon(icons[0]) as BitmapSource, Native.ShellIcons.KeepSize); }
        finally { DestroyIcon(icons[0]); }
    }

    // ------------------------------------------------------------ mode test

    /// <summary>Ouvre un volet du petit dock et renvoie son contenu (pour la capture d'écran du mode test).</summary>
    public FrameworkElement? TestOpenFlyout(string kind)
    {
        Button? b = kind switch { "lang" => _elements.Find(BarTypes.Lang), "net" => _elements.Find(BarTypes.Network), "sound" => _elements.Find(BarTypes.Sound), _ => RightContent.Children.OfType<Button>().FirstOrDefault() };
        b?.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        return _flyout?.Child as FrameworkElement;
    }

    public void TestCloseFlyout() { if (_flyout != null) _flyout.IsOpen = false; }

    public string TestCornerState()
    {
        var hkl = CurrentLayout();
        return $"langue {LangCode(hkl)} ({LangName(hkl)}), claviers installés {Layouts().Length} ; " +
               $"réseau « {_elements.Network.Summary} » ; son {_elements.Sound.Level} ; corbeille {_elements.BinCount} élément(s), icône {_elements.BinImagePixels} px ; " +
               $"petits docks {LeftDock.ActualWidth:0}×{LeftDock.ActualHeight:0} et {RightDock.ActualWidth:0}×{RightDock.ActualHeight:0}, menu alimentation {_elements.PowerItems().Count()} entrées";
    }
}