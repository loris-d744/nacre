using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Nacre.Models;
using Nacre.Services;
using static Nacre.Native.NativeMethods;

namespace Nacre.Views;

/// <summary>
/// La petite fenêtre de recherche qui s'ouvre avec la touche Windows : on tape, Entrée ouvre.
/// Verre « acrylique » de Windows 11, donc elle reste lisible par-dessus n'importe quelle appli.
/// </summary>
public sealed class SearchWindow : Window
{
    private const double W = 640, RowH = 52;
    private const int MaxRows = 7;
    private bool _menuOpen;

    private readonly TextBox _box = new();
    private readonly TextBlock _hint = new();
    private readonly StackPanel _rows = new();
    private readonly TextBlock _empty = new();
    private readonly Border _card = new();
    private readonly ScaleTransform _scale = new(1, 1);
    private readonly List<(string name, string kind, ImageSource? icon, Action launch, object item)> _results = new();
    private int _selected;
    private bool _closing;

    private Library Lib => App.Current.Library;

    public SearchWindow()
    {
        Title = T("Nacre — recherche");
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Topmost = true;
        Width = W;
        SizeToContent = SizeToContent.Height;
        Background = Brushes.Transparent;
        SetResourceReference(FontFamilyProperty, "UiFont");
        Foreground = Ink.A(0xF2);
        WindowStartupLocation = WindowStartupLocation.Manual;

        // Champ de recherche
        var glyph = new TextBlock
        {
            Text = "", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 20, Opacity = 0.75,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 14, 0),
        };
        _box.Background = Brushes.Transparent;
        _box.BorderThickness = new Thickness(0);
        _box.Foreground = Foreground;
        _box.CaretBrush = Ink.Full;
        _box.FontSize = 22;
        _box.VerticalContentAlignment = VerticalAlignment.Center;
        _box.TextChanged += (_, _) => Update();
        _hint.Text = T("Rechercher une appli ou un jeu");
        _hint.FontSize = 22;
        _hint.Opacity = 0.45;
        _hint.IsHitTestVisible = false;
        _hint.VerticalAlignment = VerticalAlignment.Center;
        _hint.Margin = new Thickness(3, 0, 0, 0);
        var field = new Grid();
        field.Children.Add(_box);
        field.Children.Add(_hint);
        var top = new DockPanel { Height = 58, Margin = new Thickness(18, 6, 18, 0) };
        DockPanel.SetDock(glyph, Dock.Left);
        top.Children.Add(glyph);
        top.Children.Add(field);

        _empty.Text = T("Aucun résultat");
        _empty.Opacity = 0.55;
        _empty.FontSize = 15;
        _empty.Margin = new Thickness(26, 6, 0, 16);
        _empty.Visibility = Visibility.Collapsed;

        var footer = new TextBlock
        {
            Text = T("Entrée pour ouvrir  ·  ↑ ↓ pour choisir  ·  Échap pour fermer"),
            FontSize = 12, Opacity = 0.45, Margin = new Thickness(26, 4, 0, 14),
        };

        var stack = new StackPanel();
        stack.Children.Add(top);
        stack.Children.Add(new Border { Height = 1, Background = Ink.A(0x26), Margin = new Thickness(16, 2, 16, 8) });
        stack.Children.Add(_rows);
        stack.Children.Add(_empty);
        stack.Children.Add(footer);

        // Teinte sombre par-dessus l'acrylique, pour garder le texte lisible sur un fond clair
        _card.Background = Ink.Well(0x70, 0x12, 0x14, 0x1C);
        _card.Child = stack;
        _card.RenderTransformOrigin = new Point(0.5, 0);
        _card.RenderTransform = _scale;
        Content = _card;

        SourceInitialized += (_, _) => MakeAcrylic();
        Deactivated += (_, _) => { if (!_menuOpen) Hide2(); };
        PreviewKeyDown += OnKey;
    }

    // ------------------------------------------------------------ verre acrylique (DWM)

    private void MakeAcrylic()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var ex = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
        SetWindowLongPtr(hwnd, GWL_EXSTYLE, new IntPtr(ex | WS_EX_TOOLWINDOW));
        MakeSeeThrough(HwndSource.FromHwnd(hwnd));
        int round = 2 /* coins arrondis */, acrylic = 3;
        SetTone();
        DwmSetWindowAttribute(hwnd, 33, ref round, sizeof(int));  // coins arrondis
        DwmSetWindowAttribute(hwnd, 38, ref acrylic, sizeof(int)); // fond acrylique
    }

    // ------------------------------------------------------------ ouverture / fermeture

    /// <summary>L'acrylique de Windows, sombre ou clair comme le thème.</summary>
    private void SetTone()
    {
        int dark = Ink.Light ? 0 : 1;
        DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, 20, ref dark, sizeof(int));
    }

    public void Toggle()
    {
        if (IsVisible && IsActive) { Hide2(); return; }
        ShowSearch();
    }

    public void ShowSearch()
    {
        _closing = false;
        SetTone();
        _box.Text = "";
        Update();
        // En haut au centre, à un tiers de la hauteur, comme Spotlight
        Left = (SystemParameters.PrimaryScreenWidth - W) / 2;
        Top = SystemParameters.WorkArea.Top + SystemParameters.WorkArea.Height * 0.22;
        Top = Math.Max(Top, BarWindow.TopInset + 12); // jamais sous la barre en haut (même cachée : elle ressort)
        Show();
        Activate();
        ForceForeground();
        _box.Focus();
        Keyboard.Focus(_box);

        Motion.Scale(_scale, Motion.Settle, 1, from: 0.92);
        Motion.Run(this, OpacityProperty, Motion.FadeFast, 1, from: 0);
    }

    /// <summary>Windows refuse parfois le premier plan à une appli qui n'a pas été cliquée : on le demande poliment.</summary>
    private void ForceForeground()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        var fg = GetForegroundWindow();
        uint fgThread = GetWindowThreadProcessId(fg, out _), me = GetCurrentThreadId();
        if (fgThread != me) AttachThreadInput(me, fgThread, true);
        SetForegroundWindow(hwnd);
        if (fgThread != me) AttachThreadInput(me, fgThread, false);
    }

    private void Hide2()
    {
        if (_closing || !IsVisible) return;
        _closing = true;
        Motion.Run(this, OpacityProperty, Motion.FadeFast, 0, then: () => { if (_closing) Hide(); });
    }

    // ------------------------------------------------------------ résultats

    internal static int Score(string name, string q)
    {
        var ci = CultureInfo.CurrentCulture.CompareInfo;
        const CompareOptions opt = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;
        if (ci.IsPrefix(name, q, opt)) return 0;
        // Début d'un mot (« music » trouve « Apple Music »)
        int i = ci.IndexOf(name, q, opt);
        if (i > 0 && !char.IsLetterOrDigit(name[i - 1])) return 1;
        return i >= 0 ? 2 : -1;
    }

    private void Update()
    {
        var q = _box.Text.Trim();
        _hint.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _results.Clear();
        if (q.Length == 0)
        {
            // Sans recherche : les applis du dock et « Mes applis »
            foreach (var a in Lib.Dock.Concat(Lib.Apps.Where(x => x.IsHome)).Distinct().Take(MaxRows))
                _results.Add((a.Name, T("Appli"), a.Icon, () => Lib.Launch(a), a));
        }
        else
        {
            var found = new List<(int score, string name, string kind, ImageSource? icon, Action launch, object item)>();
            foreach (var a in Lib.Apps)
                if (Score(a.Name, q) is int s and >= 0) found.Add((s, a.Name, T("Appli"), a.Icon, () => Lib.Launch(a), a));
            foreach (var g in Lib.Games)
                if (Score(g.Name, q) is int s and >= 0)
                    found.Add((s, g.Name, g.Installed ? T("Jeu") + " · " + g.Platform : T("Jeu · à installer"), g.Icon ?? g.Logo, () => Lib.Launch(g), g));
            foreach (var f in found.OrderBy(f => f.score).ThenBy(f => f.name.Length).ThenBy(f => f.name).Take(MaxRows))
                _results.Add((f.name, f.kind, f.icon, f.launch, f.item));
        }
        _selected = 0;
        _empty.Visibility = _results.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        BuildRows();
    }

    private void BuildRows()
    {
        _rows.Children.Clear();
        for (int i = 0; i < _results.Count; i++)
        {
            var (name, kind, icon, _, item) = _results[i];
            int index = i;
            var art = new Grid { Width = 34, Height = 34, Margin = new Thickness(0, 0, 14, 0) };
            if (icon != null) art.Children.Add(new Image { Source = icon, Stretch = Stretch.Uniform });
            else
                art.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(9), Background = (Brush)Application.Current.Resources["AccentSoft"],
                    Child = new TextBlock { Text = name[..1].ToUpperInvariant(), FontSize = 16, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
                });
            var label = new TextBlock { Text = name, FontSize = 16, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var tag = new TextBlock { Text = kind, FontSize = 13, Opacity = 0.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
            var row = new DockPanel { Height = RowH, Margin = new Thickness(14, 0, 14, 0) };
            DockPanel.SetDock(art, Dock.Left);
            DockPanel.SetDock(tag, Dock.Right);
            row.Children.Add(art);
            row.Children.Add(tag);
            row.Children.Add(label);
            var border = new Border { CornerRadius = new CornerRadius(12), Margin = new Thickness(10, 0, 10, 2), Child = row, Cursor = Cursors.Hand };
            border.MouseEnter += (_, _) => { _selected = index; Highlight(); };
            border.MouseLeftButtonUp += (_, _) => { _selected = index; Open(); };
            border.ContextMenu = AppActions.Menu(item, Hide2);
            border.ContextMenuOpening += (_, _) => { _selected = index; Highlight(); _menuOpen = true; };
            border.ContextMenu.Closed += (_, _) => _menuOpen = false;
            _rows.Children.Add(border);
        }
        Highlight();
    }

    private void Highlight()
    {
        for (int i = 0; i < _rows.Children.Count; i++)
            ((Border)_rows.Children[i]).Background = i == _selected
                ? (Brush)Application.Current.Resources["AccentHover"]
                : Brushes.Transparent;
    }

    private void Open()
    {
        if (_selected < 0 || _selected >= _results.Count) return;
        var launch = _results[_selected].launch;
        Hide2();
        try { launch(); }
        catch (Exception ex) { App.Log(ex); }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Hide2();
                e.Handled = true;
                break;
            case Key.Enter:
                Open();
                e.Handled = true;
                break;
            case Key.Down:
                if (_results.Count > 0) { _selected = (_selected + 1) % _results.Count; Highlight(); }
                e.Handled = true;
                break;
            case Key.Up:
                if (_results.Count > 0) { _selected = (_selected - 1 + _results.Count) % _results.Count; Highlight(); }
                e.Handled = true;
                break;
        }
    }

    // ------------------------------------------------------------ mode test (--capture)

    internal IEnumerable<string> TestSearch(string query)
    {
        _box.Text = query;
        return _results.Select(r => $"{r.name} ({r.kind})");
    }

    /// <summary>Ouvre le menu clic droit du premier résultat et en donne les lignes.</summary>
    internal IEnumerable<string> TestMenu()
    {
        if (_rows.Children.Count == 0 || _rows.Children[0] is not FrameworkElement row || row.ContextMenu is not ContextMenu cm) return [];
        _menuOpen = true;
        cm.PlacementTarget = row;
        cm.IsOpen = true;
        return cm.Items.OfType<MenuItem>().Select(m => m.Header?.ToString() ?? "");
    }
}
