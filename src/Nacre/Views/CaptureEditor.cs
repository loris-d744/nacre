using System.Windows;
using System.Windows.Controls;
using System.Windows.Ink;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Nacre.Services;
using ShapePath = System.Windows.Shapes.Path;

namespace Nacre.Views;

/// <summary>
/// Annoter une capture : stylo, surligneur, flèche, cadre, recadrer, annuler. « Copier » et « Enregistrer » prennent
/// l'image annotée en pleine taille (le fichier de la capture est remplacé ; fermer sans enregistrer le laisse tel quel).
/// </summary>
public static class CaptureEditor
{
    private enum Tool { Pen, Marker, Arrow, Box, Crop }

    private static Window? _open;
    private static readonly FontFamily Icons = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    public static void Open(BitmapSource image, string? path)
    {
        _open?.Close();
        var area = SystemParameters.WorkArea;
        double boxW = Math.Min(area.Width * 0.82, Math.Max(520, image.PixelWidth)), boxH = Math.Min(area.Height * 0.68, Math.Max(300, image.PixelHeight));
        var w = Ui.DarkWindow(null, "Annoter la capture", boxW + 80);
        _open = w;
        w.Closed += (_, _) => { if (_open == w) _open = null; Memory.TrimSoon(); };

        var baseImage = image;
        var img = new Image { Source = baseImage, Stretch = Stretch.Fill };
        var ink = new InkCanvas { Background = Brushes.Transparent, EditingMode = InkCanvasEditingMode.Ink };
        var shapes = new Canvas { Background = Brushes.Transparent, IsHitTestVisible = false };
        var cropBox = new Rectangle { Stroke = Brushes.White, StrokeThickness = 2, StrokeDashArray = new DoubleCollection { 4, 3 }, Visibility = Visibility.Collapsed, Fill = new SolidColorBrush(Color.FromArgb(0x30, 255, 255, 255)) };
        shapes.Children.Add(cropBox);
        var stage = new Grid { ClipToBounds = true, Children = { img, ink, shapes } };
        void Size() { stage.Width = baseImage.PixelWidth; stage.Height = baseImage.PixelHeight; }
        Size();
        var view = new Viewbox { Width = boxW, Height = boxH, Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = stage };
        var holder = new Border { CornerRadius = new CornerRadius(8), Background = new SolidColorBrush(Color.FromArgb(0x40, 0, 0, 0)), Padding = new Thickness(6), Child = view, Margin = new Thickness(0, 12, 0, 12) };
        holder.MouseLeftButtonDown += (_, e) => e.Handled = true; // jamais déplacer la fenêtre en dessinant

        // Épaisseurs en pixels de l'image, pour qu'un trait paraisse pareil quelle que soit la taille de la capture
        double K() => Math.Max(1, baseImage.PixelWidth / Math.Max(1, Math.Min(boxW, baseImage.PixelWidth)));

        var colors = new[] { Theme.AccentOf(Theme.Current), Color.FromRgb(0xFF, 0x45, 0x3A), Color.FromRgb(0xFF, 0xD6, 0x0A), Color.FromRgb(0x30, 0xD1, 0x58), Colors.White, Color.FromRgb(0x1C, 0x1C, 0x1E) };
        Color color = colors[1];
        var tool = Tool.Pen;
        var undo = new Stack<Action>();
        var status = new TextBlock { FontSize = 12, Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };

        void Brush()
        {
            ink.DefaultDrawingAttributes = new DrawingAttributes
            {
                Color = tool == Tool.Marker ? Color.FromArgb(0xFF, color.R, color.G, color.B) : color,
                Width = (tool == Tool.Marker ? 18 : 4) * K(), Height = (tool == Tool.Marker ? 18 : 4) * K(),
                IsHighlighter = tool == Tool.Marker, FitToCurve = true,
                StylusTip = tool == Tool.Marker ? StylusTip.Rectangle : StylusTip.Ellipse,
            };
            bool drawing = tool is Tool.Pen or Tool.Marker;
            ink.EditingMode = drawing ? InkCanvasEditingMode.Ink : InkCanvasEditingMode.None;
            shapes.IsHitTestVisible = !drawing;
            shapes.Cursor = drawing ? null : Cursors.Cross;
        }
        ink.StrokeCollected += (_, e) => { var s = e.Stroke; undo.Push(() => ink.Strokes.Remove(s)); };

        // --- Flèche, cadre, recadrage : glisser sur l'image ---
        Point? from = null;
        Shape? drawn = null;
        shapes.MouseLeftButtonDown += (_, e) =>
        {
            from = e.GetPosition(stage);
            shapes.CaptureMouse();
            if (tool == Tool.Crop) { cropBox.Visibility = Visibility.Visible; Place(cropBox, from.Value, from.Value); return; }
            drawn = tool == Tool.Arrow
                ? new ShapePath { Stroke = new SolidColorBrush(color), StrokeThickness = 4 * K(), StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round, StrokeLineJoin = PenLineJoin.Round }
                : new Rectangle { Stroke = new SolidColorBrush(color), StrokeThickness = 4 * K(), RadiusX = 3 * K(), RadiusY = 3 * K() };
            shapes.Children.Insert(shapes.Children.Count - 1, drawn); // le cadre de recadrage reste au-dessus
        };
        shapes.MouseMove += (_, e) =>
        {
            if (from is not Point a || e.LeftButton != MouseButtonState.Pressed) return;
            var b = e.GetPosition(stage);
            if (tool == Tool.Crop) Place(cropBox, a, b);
            else if (drawn is ShapePath p) p.Data = Arrow(a, b, 18 * K());
            else if (drawn != null) Place(drawn, a, b);
        };
        shapes.MouseLeftButtonUp += (_, e) =>
        {
            shapes.ReleaseMouseCapture();
            if (from is not Point a) return;
            from = null;
            var b = e.GetPosition(stage);
            if (tool == Tool.Crop)
            {
                cropBox.Visibility = Visibility.Collapsed;
                var r = new Rect(a, b);
                r.Intersect(new Rect(0, 0, baseImage.PixelWidth, baseImage.PixelHeight));
                if (r.IsEmpty || r.Width < 8 || r.Height < 8) return;
                Crop(new Int32Rect((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height));
                return;
            }
            var shape = drawn;
            drawn = null;
            if (shape == null) return;
            if ((b - a).Length < 4) { shapes.Children.Remove(shape); return; }
            undo.Push(() => shapes.Children.Remove(shape));
        };

        // Tout dessiner en pleine taille : l'image, les traits et les formes
        BitmapSource Render()
        {
            int pw = baseImage.PixelWidth, ph = baseImage.PixelHeight;
            cropBox.Visibility = Visibility.Collapsed;
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
                dc.DrawRectangle(new VisualBrush(stage) { ViewboxUnits = BrushMappingMode.Absolute, Viewbox = new Rect(0, 0, pw, ph), Stretch = Stretch.Fill }, null, new Rect(0, 0, pw, ph));
            var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
            rtb.Render(dv);
            rtb.Freeze();
            return rtb;
        }

        void Crop(Int32Rect r)
        {
            var before = baseImage;
            var strokes = ink.Strokes; // les mêmes traits, pas une copie : « Annuler » doit encore pouvoir les retirer un à un
            var kept = shapes.Children.OfType<Shape>().Where(s => s != cropBox).ToList();
            var cut = new CroppedBitmap(Render(), r);
            cut.Freeze();
            Set(cut, new StrokeCollection(), new List<Shape>());
            undo.Push(() => Set(before, strokes, kept));
        }

        void Set(BitmapSource b, StrokeCollection strokes, List<Shape> list)
        {
            baseImage = b;
            img.Source = b;
            ink.Strokes = strokes;
            foreach (var s in shapes.Children.OfType<Shape>().Where(s => s != cropBox).ToList()) shapes.Children.Remove(s);
            foreach (var s in list) shapes.Children.Insert(shapes.Children.Count - 1, s);
            Size();
            Brush();
        }

        // --- Barre d'outils ---
        var chip = (Style)Application.Current.Resources["Chip"];
        var tools = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        foreach (var (t, glyph, name) in new[] { (Tool.Pen, "\uEDFB", "Stylo"), (Tool.Marker, "\uE7E6", "Surligneur"), (Tool.Arrow, "\uE72A", "Flèche"), (Tool.Box, "\uE739", "Cadre"), (Tool.Crop, "\uE7A8", "Recadrer") })
        {
            var rb = new RadioButton { Style = chip, GroupName = "annot" + w.GetHashCode(), IsChecked = t == tool, ToolTip = T(name), Content = Labeled(glyph, T(name)) };
            rb.Checked += (_, _) => { tool = t; Brush(); };
            tools.Children.Add(rb);
        }
        var swatches = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(8, 0, 0, 6), VerticalAlignment = VerticalAlignment.Center };
        var rings = new List<Border>();
        foreach (var c in colors)
        {
            var ring = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12), Margin = new Thickness(2, 0, 2, 0), BorderThickness = new Thickness(2), Cursor = Cursors.Hand,
                BorderBrush = c == color ? Brushes.White : Brushes.Transparent, Child = new Border { Margin = new Thickness(2), CornerRadius = new CornerRadius(9), Background = new SolidColorBrush(c),
                    BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(Color.FromArgb(0x50, 255, 255, 255)) } }; // le noir se voit sur le fond sombre
            ring.MouseLeftButtonUp += (_, _) => { color = c; foreach (var o in rings) o.BorderBrush = o == ring ? Brushes.White : Brushes.Transparent; Brush(); };
            ring.MouseLeftButtonDown += (_, e) => e.Handled = true;
            rings.Add(ring);
            swatches.Children.Add(ring);
        }
        tools.Children.Add(swatches);

        var undoBtn = Ui.Button(T("Annuler"));
        undoBtn.Click += (_, _) => { if (undo.Count > 0) undo.Pop()(); };
        var copy = Ui.Button(T("Copier"));
        copy.Click += (_, _) => { CaptureResult.Copy(Render()); status.Text = T("Copiée"); };
        var save = Ui.Button(T("Enregistrer"), primary: true);
        save.Click += (_, _) => DoSave();
        var close = Ui.Button(T("Fermer"));
        close.Click += (_, _) => w.Close();
        void DoSave()
        {
            var shot = Render();
            try
            {
                string dir = ScreenGrab.Folder();
                path ??= System.IO.Path.Combine(dir, CaptureMath.FileName(T("Capture d'écran"), DateTime.Now, f => File.Exists(System.IO.Path.Combine(dir, f))));
                string target = path;
                Task.Run(() => { try { ScreenGrab.Save(ScreenGrab.Png(shot), target); } catch (Exception ex) { App.Log(ex); } });
                status.Text = T("Enregistrée");
            }
            catch (Exception ex) { App.Log(ex); status.Text = T("Impossible d'enregistrer"); }
        }

        var bottom = new DockPanel { LastChildFill = false };
        bottom.Children.Add(Docked(undoBtn, Dock.Left));
        bottom.Children.Add(Docked(status, Dock.Left));
        bottom.Children.Add(Docked(close, Dock.Right));
        bottom.Children.Add(Docked(save, Dock.Right));
        bottom.Children.Add(Docked(copy, Dock.Right));

        w.Content = Ui.Frame(new StackPanel { Children = { Ui.Title(T("Annoter la capture")), tools, holder, bottom } });
        w.PreviewKeyDown += (_, e) =>
        {
            if (Keyboard.Modifiers != ModifierKeys.Control) return;
            if (e.Key == Key.Z && undo.Count > 0) { undo.Pop()(); e.Handled = true; }
            else if (e.Key == Key.C) { CaptureResult.Copy(Render()); status.Text = T("Copiée"); e.Handled = true; }
            else if (e.Key == Key.S) { DoSave(); e.Handled = true; }
        };
        Brush();
        w.Show();
        WindowOrder.Activate(new System.Windows.Interop.WindowInteropHelper(w).Handle);
    }

    private static UIElement Docked(UIElement e, Dock d)
    {
        DockPanel.SetDock(e, d);
        if (e is FrameworkElement f && f is Button) f.Margin = d == Dock.Right ? new Thickness(8, 0, 0, 0) : new Thickness(0, 0, 8, 0);
        return e;
    }

    private static StackPanel Labeled(string glyph, string text) => new()
    {
        Orientation = Orientation.Horizontal,
        Children =
        {
            new TextBlock { Text = glyph, FontFamily = Icons, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 7, 0) },
            new TextBlock { Text = text, FontSize = 13, VerticalAlignment = VerticalAlignment.Center },
        },
    };

    private static void Place(FrameworkElement e, Point a, Point b)
    {
        Canvas.SetLeft(e, Math.Min(a.X, b.X));
        Canvas.SetTop(e, Math.Min(a.Y, b.Y));
        e.Width = Math.Abs(b.X - a.X);
        e.Height = Math.Abs(b.Y - a.Y);
    }

    /// <summary>Une flèche de a vers b : le trait et deux branches de pointe.</summary>
    private static Geometry Arrow(Point a, Point b, double head)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(a, false, false);
            c.LineTo(b, true, true);
            var d = a - b;
            if (d.Length > 0.1)
            {
                d.Normalize();
                double len = Math.Min(head, (a - b).Length * 0.6);
                foreach (double angle in new[] { 28.0, -28.0 })
                {
                    var m = new RotateTransform(angle).Value;
                    var tip = b + m.Transform(d) * len;
                    c.BeginFigure(b, false, false);
                    c.LineTo(tip, true, true);
                }
            }
        }
        g.Freeze();
        return g;
    }
}
