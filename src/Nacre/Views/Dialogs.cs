using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Nacre.Views;

/// <summary>Petites fenêtres de dialogue au style de Nacre, construites en code.</summary>
public static class Ui
{
    public static Brush B(string hex) => (Brush)new BrushConverter().ConvertFromString(hex)!;

    /// <summary>Fenêtre sombre arrondie, déplaçable à la souris.</summary>
    public static Window DarkWindow(Window? owner, string title, double width)
    {
        var w = new Window
        {
            Title = title,
            Width = width,
            SizeToContent = SizeToContent.Height,
            WindowStyle = WindowStyle.None,
            AllowsTransparency = true,
            Background = Brushes.Transparent,
            ResizeMode = ResizeMode.NoResize,
            WindowStartupLocation = owner != null ? WindowStartupLocation.CenterOwner : WindowStartupLocation.CenterScreen,
            Owner = owner,
            ShowInTaskbar = false,
            Topmost = true,
            Foreground = Brushes.White,
        };
        w.SetResourceReference(Control.FontFamilyProperty, "UiFont"); // suit le choix de police en direct
        bool dragged = false;
        w.MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) try { dragged = true; w.DragMove(); } catch { } };
        // La fenêtre change de hauteur (onglet plus long, liste dépliée) : elle grandit des deux côtés
        // pour rester centrée (sauf si on l'a déplacée), et ne sort jamais de l'écran ni ne passe sous le dock.
        w.SizeChanged += (_, e) =>
        {
            if (!e.HeightChanged || !w.IsLoaded) return;
            var area = SystemParameters.WorkArea;
            double bottom = area.Bottom - BarWindow.ClearBottom - 8;
            double top = dragged ? w.Top : w.Top - (e.NewSize.Height - e.PreviousSize.Height) / 2;
            w.Top = Math.Max(area.Top + BarWindow.ClearTop + 8, Math.Min(top, bottom - e.NewSize.Height));
        };
        w.KeyDown += (_, e) => { if (e.Key == Key.Escape) w.Close(); };
        return w;
    }

    public static Border Frame(UIElement content)
    {
        var f = new Border
        {
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24, 20, 24, 20),
            Margin = new Thickness(12),
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 24, ShadowDepth = 0, Opacity = 0.5 },
            Child = content,
        };
        // Couleurs et forme de l'ambiance, en direct
        f.SetResourceReference(Border.BackgroundProperty, "PanelBack");
        f.SetResourceReference(Border.BorderBrushProperty, "PanelEdge");
        f.SetResourceReference(Border.CornerRadiusProperty, "PanelRadius");
        return f;
    }

    public static TextBlock Title(string text) => new() { Text = text, FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 14) };
    public static TextBlock Label(string text) => new() { Text = text, FontSize = 13, Foreground = B("#B3FFFFFF"), Margin = new Thickness(0, 10, 0, 5), TextWrapping = TextWrapping.Wrap };

    public static TextBox TextBox(string text = "") => new()
    {
        Text = text,
        FontSize = 14,
        Padding = new Thickness(8, 6, 8, 6),
        Background = B("#14FFFFFF"),
        Foreground = Brushes.White,
        CaretBrush = Brushes.White,
        BorderBrush = B("#33FFFFFF"),
        BorderThickness = new Thickness(1),
    };

    public static Button Button(string text, bool primary = false)
    {
        var style = (Style)Application.Current.Resources[primary ? "PrimaryButton" : "GlassButton"];
        var b = new Button { Style = style, Margin = new Thickness(8, 0, 0, 0) };
        b.Content = new TextBlock { Text = text, FontSize = 14 };
        if (primary) b.Padding = new Thickness(20, 8, 20, 8);
        return b;
    }

    public static StackPanel Buttons(params Button[] buttons)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) };
        foreach (var b in buttons) p.Children.Add(b);
        return p;
    }

    public static StackPanel Row(params UIElement[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }
}

/// <summary>Demande un texte (renommer…).</summary>
public static class InputWindow
{
    public static string? Ask(Window? owner, string title, string label, string initial)
    {
        var w = Ui.DarkWindow(owner, title, 460);
        var box = Ui.TextBox(initial);
        string? result = null;
        var ok = Ui.Button("Valider", primary: true);
        var cancel = Ui.Button("Annuler");
        ok.Click += (_, _) => { result = box.Text; w.Close(); };
        cancel.Click += (_, _) => w.Close();
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { result = box.Text; w.Close(); } };

        var panel = new StackPanel();
        panel.Children.Add(Ui.Title(title));
        panel.Children.Add(Ui.Label(label));
        panel.Children.Add(box);
        panel.Children.Add(Ui.Buttons(cancel, ok));
        w.Content = Ui.Frame(panel);
        w.Loaded += (_, _) => { box.Focus(); box.SelectAll(); };
        w.ShowDialog();
        return result;
    }
}
