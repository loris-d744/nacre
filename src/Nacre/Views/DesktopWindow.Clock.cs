using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>L'horloge de l'écran d'accueil, réglable dans « Personnaliser » (taille, police, épaisseur, couleur, format).</summary>
public partial class DesktopWindow
{
    private string ClockPattern => Theme.Current.ClockFormat switch
    {
        "24s" => "HH:mm:ss",
        "12" => "h:mm tt",
        _ => "HH:mm",
    };

    private void InitClock()
    {
        Theme.Changed += ApplyClock;
        ApplyClock();
        // Clic droit sur l'heure : ses réglages
        ClockPanel.MouseRightButtonUp += (_, e) =>
        {
            if (_expanded || _editing) return;
            var menu = new ContextMenu();
            menu.Add("Personnaliser l'horloge…", "\uE713", () => SettingsWindow.Open(page: "Bureau"));
            menu.Show(ClockPanel);
            e.Handled = true;
        };
    }

    private void ApplyClock()
    {
        var t = Theme.Current;
        // La taille choisie est celle d'un grand écran : sur un petit écran, l'heure se réduit d'elle-même
        double size = Math.Clamp(t.ClockSize, 50, 300) * SafeArea.Fit, k = size / 150;
        var font = new FontFamily(t.ClockFont + ", Segoe UI");
        ClockText.FontSize = size;
        ClockText.FontFamily = font;
        ClockText.FontWeight = t.ClockWeight switch
        {
            "Thin" => FontWeights.Thin,
            "Normal" => FontWeights.Normal,
            "Bold" => FontWeights.Bold,
            _ => FontWeights.Light,
        };
        if (t.ClockColor == "accent") ClockText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
        else
        {
            Color c;
            try { c = (Color)ColorConverter.ConvertFromString(t.ClockColor); } catch { c = Colors.White; }
            var b = new SolidColorBrush(c);
            b.Freeze();
            ClockText.Foreground = b;
        }
        // Le halo aide à lire sur le fond : sombre derrière un texte clair, clair derrière un texte sombre
        var clock = ((SolidColorBrush)ClockText.Foreground).Color;
        Halo(ClockText, 0.299 * clock.R + 0.587 * clock.G + 0.114 * clock.B < 110);
        Halo(DateText, t.Light);
        (ShadeTop.Color, ShadeBottom.Color) = t.Light ? (Color.FromArgb(0x14, 255, 255, 255), Color.FromArgb(0x24, 255, 255, 255)) : (Color.FromArgb(0x26, 0, 0, 0), Color.FromArgb(0x66, 0, 0, 0));
        DateText.Visibility = t.ClockDate ? Visibility.Visible : Visibility.Collapsed;
        DateText.FontFamily = font;
        DateText.FontSize = Math.Clamp(26 * k, 14, 44);
        DateText.Margin = new Thickness(0, -14 * k, 0, 0);
        ClockText.Text = DateTime.Now.ToString(ClockPattern, CultureInfo.InvariantCulture);
        // L'heure prend plus ou moins de place : les widgets qui la touchent se déplacent
        if (IsLoaded) Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => { RecheckWidgets(); if (_editing) DrawZones(); });
    }

    private static void Halo(TextBlock text, bool light)
    {
        if (text.Effect is System.Windows.Media.Effects.DropShadowEffect { IsFrozen: false } e) e.Color = light ? Colors.White : Colors.Black;
    }
}
