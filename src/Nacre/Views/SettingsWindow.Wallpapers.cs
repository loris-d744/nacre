using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>L'onglet « Fond d'écran » : l'aperçu, le fond de l'utilisateur, puis toutes les images de Nacre rangées par genre.</summary>
public static partial class SettingsWindow
{
    /// <param name="preview">Applique le thème en direct et redessine les aperçus.</param>
    private static UIElement WallpaperPage(Window w, ThemeSettings t, Func<string?> getWallpaper, Action<string?> setWallpaper, Action preview, List<Action> refresh, Action rebuild)
    {
        var app = App.Current;
        var panel = new StackPanel();
        panel.Children.Add(PageHeader("Fond d'écran", "Clique sur une image pour la voir tout de suite sur ton bureau, puis « Enregistrer » pour la garder."));
        double ratio = Math.Max(1.5, Screens.Ratio);
        panel.Children.Add(LiveHolder(() => AmbianceScene(t, getWallpaper(), Math.Clamp(SceneW / ratio, 210, 330), widget: false), refresh));

        // --- Le fond de l'ambiance ou celui de l'utilisateur ---
        string mine = Styles.AmbianceOf(t).Theme.Backdrop;
        var marks = new List<Action>(); // met à jour ce qui est coché
        bool marking = false;
        void Mark() { marking = true; foreach (var m in marks) m(); marking = false; }

        void UseBackdrop(string id)
        {
            t.Backdrop = id;
            preview();
            Mark();
            if (t.KeepBackdrop) rebuild(); // les ambiances se montrent avec le fond gardé
        }
        void UseOwn(string? path)
        {
            t.Backdrop = "";
            setWallpaper(path);
            app.TryWallpaper(path); // avant le thème : le fond n'est lu qu'une fois
            Theme.Apply(t);
            preview();
            Mark();
            if (t.KeepBackdrop) rebuild();
        }

        RadioButton Source(string text, Func<bool> on, Action pick, bool again = false)
        {
            var rb = new RadioButton { Style = (Style)Application.Current.Resources["Chip"], GroupName = "wp" + w.GetHashCode(), Content = T(text), IsChecked = on() };
            // « Checked » suit aussi les lecteurs d'écran. « Image perso… » se reclique pour en prendre une autre ; elle ouvre une fenêtre,
            // donc après coup : sinon le bouton resterait bloqué pendant ce temps
            bool fresh = false;
            void Choose() { fresh = true; rb.Dispatcher.BeginInvoke(() => { fresh = false; pick(); Mark(); }); }
            rb.Checked += (_, _) => { if (marking) return; if (again) Choose(); else pick(); };
            if (again) rb.Click += (_, _) => { if (!fresh) Choose(); };
            marks.Add(() => rb.IsChecked = on());
            return rb;
        }
        var file = new TextBlock { FontSize = 12, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Foreground = DimText, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 200 };
        void ShowFile() => file.Text = t.Backdrop.Length == 0 && getWallpaper() is string p ? Path.GetFileName(p) : "";
        ShowFile();
        marks.Add(ShowFile);
        panel.Children.Add(Card(null, "Seul le fond de Nacre change : celui de Windows et Wallpaper Engine ne sont jamais modifiés.",
            Ui.Row(
                Source("Fond de l'ambiance", () => t.Backdrop == mine, () => UseBackdrop(mine)),
                Source("Fond d'écran Windows", () => t.Backdrop.Length == 0 && getWallpaper() == null, () => UseOwn(null)),
                Source("Image perso…", () => t.Backdrop.Length == 0 && getWallpaper() != null, () =>
                {
                    var dlg = new OpenFileDialog { Title = T("Image de fond du bureau"), Filter = "Images|*.jpg;*.jpeg;*.png;*.webp;*.bmp" };
                    if (dlg.ShowDialog(w) == true) UseOwn(dlg.FileName);
                }, again: true),
                file),
            SwitchRow("Garder mon fond d'écran", "Changer d'ambiance ou de style ne change plus le fond.", t.KeepBackdrop, v => { t.KeepBackdrop = v; preview(); rebuild(); })));

        // --- Les images de Nacre, ou celles qu'on cherche en ligne ---
        double tileWidth = ratio >= 2 ? 200 : 148; // trois par ligne sur un écran ultra-large (images allongées), quatre sinon
        string? Own() => t.Backdrop.Length == 0 ? getWallpaper() : null;
        List<Action> onlineMarks = new(), keptMarks = new();
        marks.Add(() => { foreach (var m in onlineMarks.Concat(keptMarks).ToList()) m(); });
        var local = new StackPanel();
        var online = new Border();
        void ShowSide(bool web)
        {
            _online.Shown = web;
            if (web) online.Child ??= OnlinePanel(w, tileWidth, ratio, Own, UseOwn, onlineMarks);
            (local.Visibility, online.Visibility) = web ? (Visibility.Collapsed, Visibility.Visible) : (Visibility.Visible, Visibility.Collapsed);
        }
        RadioButton Side(string text, bool web)
        {
            var rb = new RadioButton { Style = (Style)Application.Current.Resources["Chip"], GroupName = "wpside" + w.GetHashCode(), Content = T(text), IsChecked = _online.Shown == web };
            rb.Checked += (_, _) => ShowSide(web);
            return rb;
        }
        var sides = Ui.Row(Side("Fonds de Nacre", false), Side("Chercher en ligne", true));
        sides.Margin = new Thickness(0, 4, 0, 6);
        panel.Children.Add(sides);
        panel.Children.Add(local);
        panel.Children.Add(online);
        var kept = new StackPanel();
        local.Children.Add(kept);

        // --- Les images, par genre : lues seulement quand l'onglet s'affiche ---
        var gallery = new StackPanel();
        void Fill()
        {
            if (gallery.Children.Count > 0) return;
            FillDownloads(kept, w, tileWidth, ratio, Own, UseOwn, keptMarks);
            ShowSide(_online.Shown);
            foreach (var (name, items) in Wallpapers.For(Screens.Ratio))
            {
                gallery.Children.Add(new TextBlock { Text = T(name), FontSize = 15, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6) });
                var row = new WrapPanel { Margin = new Thickness(-4, 0, -12, 0) };
                foreach (var item in items) row.Children.Add(PictureTile(item, tileWidth, ratio));
                gallery.Children.Add(row);
            }
        }
        FrameworkElement PictureTile(Wallpaper item, double width, double shape)
        {
            var picture = new Border
            {
                Width = width, Height = Math.Round(width / shape), CornerRadius = new CornerRadius(8),
                Background = new ImageBrush(Backdrops.Tile(item.Id, Theme.AccentOf(t), (int)Math.Ceiling(width * VisualTreeHelper.GetDpi(w).DpiScaleX))) { Stretch = Stretch.UniformToFill },
            };
            var ring = new Border { CornerRadius = new CornerRadius(11), BorderThickness = new Thickness(2.5), Padding = new Thickness(1.5), Child = picture };
            void Ring()
            {
                if (t.Backdrop == item.Id) ring.SetResourceReference(Border.BorderBrushProperty, "Accent");
                else ring.BorderBrush = Brushes.Transparent;
            }
            Ring();
            marks.Add(Ring);
            var b = new Button
            {
                Style = (Style)Application.Current.Resources["Flat"], Padding = new Thickness(2), Margin = new Thickness(0, 0, 2, 4),
                Content = new StackPanel
                {
                    Children = { ring, new TextBlock { Text = T(item.Name), FontSize = 12, Margin = new Thickness(5, 4, 0, 0), MaxWidth = width, TextTrimming = TextTrimming.CharacterEllipsis } },
                },
            };
            System.Windows.Automation.AutomationProperties.SetName(b, T(item.Name));
            b.Click += (_, _) => UseBackdrop(item.Id);
            return b;
        }
        panel.IsVisibleChanged += (_, _) => { if (panel.IsVisible) Fill(); };
        local.Children.Add(gallery);
        local.Children.Add(new TextBlock
        {
            Text = T("Photos libres de droits (domaine public et CC0) de Wikimedia Commons et de la NASA. Les auteurs sont cités sur la page GitHub de Nacre."),
            Opacity = 0.6, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0),
        });
        return panel;
    }
}
