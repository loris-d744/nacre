using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Les fichiers d'un dossier, en grille ou en liste. Tout est dessiné à la main et <b>seulement ce qui est à l'écran</b> :
/// un dossier de 50 000 fichiers coûte autant qu'un dossier de 50. Le contrôle s'occupe de la souris, du clavier et de la
/// sélection ; ce qu'on fait des fichiers est demandé à la fenêtre par les évènements.
/// </summary>
public sealed class FileView : Grid
{
    public FileSelection Selection { get; } = new();
    public IReadOnlyList<FileEntry> Items => Selection.Items;
    public bool IsGrid { get; private set; } = true;
    public string SortBy { get; private set; } = FileSort.Name;
    public bool Descending { get; private set; }
    public double IconSize { get; private set; } = 96;
    /// <summary>« Plus d'infos » : des lignes en plus sous chaque nom.</summary>
    public bool Details { get; private set; }
    private bool _hasDisks;

    /// <summary>Double-clic, Entrée.</summary>
    public event Action<FileEntry>? Open;
    /// <summary>Clic molette : dans un nouvel onglet.</summary>
    public event Action<FileEntry>? OpenAside;
    public event Action? SelectionChanged;
    /// <summary>Clic droit (l'élément sous la souris est déjà sélectionné ; null : dans le vide).</summary>
    public event Action<FileEntry?>? MenuAsked;
    public event Action<string>? SortAsked;
    /// <summary>Ctrl + molette.</summary>
    public event Action<int>? ZoomAsked;
    /// <summary>La souris emmène la sélection.</summary>
    public event Action? DragStarted;

    private readonly Surface _surface;
    private readonly ScrollBar _bar = new() { Orientation = Orientation.Vertical, Width = 10, HorizontalAlignment = HorizontalAlignment.Right, SmallChange = 40 };
    private readonly Grid _header = new() { Height = 30, Visibility = Visibility.Collapsed };
    private readonly TextBlock _message = new() { FontSize = 14, Opacity = 0.6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, Margin = new Thickness(40), IsHitTestVisible = false };
    private readonly System.Windows.Threading.DispatcherTimer _autoScroll = new() { Interval = TimeSpan.FromMilliseconds(16) };

    public FileView()
    {
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition());
        Background = Brushes.Transparent; // reçoit la souris partout
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        AllowDrop = true;
        _surface = new Surface(this);
        SetRow(_surface, 1); SetRow(_bar, 1); SetRow(_message, 1);
        Children.Add(_header); Children.Add(_surface); Children.Add(_message); Children.Add(_bar);
        _bar.Scroll += (_, _) => SetOffset(_bar.Value);
        _surface.SizeChanged += (_, _) => Relayout();
        _autoScroll.Tick += (_, _) => AutoScroll();
        Loaded += (_, _) => { FileThumbs.Ready += OnReady; FileDetails.Ready += OnReady; Theme.Changed += Redraw; Redraw(); };
        Unloaded += (_, _) => { FileThumbs.Ready -= OnReady; FileDetails.Ready -= OnReady; Theme.Changed -= Redraw; _autoScroll.Stop(); };
        GotKeyboardFocus += (_, _) => Redraw();
        LostKeyboardFocus += (_, _) => Redraw();
        AutomationProperties.SetName(this, T("Fichiers"));
    }

    // ------------------------------------------------------------ contenu

    /// <summary>Montre une liste. <paramref name="keepPlace"/> : même dossier relu (la place ne bouge pas).</summary>
    public void Show(IReadOnlyList<FileEntry> items, bool grid, string sort, bool desc, double icon, bool details, bool keepPlace, double offset = 0)
    {
        (IsGrid, SortBy, Descending, IconSize, Details) = (grid, sort, desc, icon, details);
        _hasDisks = items.Any(e => e.Used != null);
        if (!keepPlace) Selection.Reset(Array.Empty<FileEntry>());
        Selection.Reset(items);
        _hover = -1;
        BuildHeader();
        if (!keepPlace) _offset = offset; // tout de suite au bon endroit : rien n'est dessiné pour rien
        Relayout(all: !keepPlace);
        if (!keepPlace) SetOffset(offset);
        SelectionChanged?.Invoke();
    }

    /// <summary>Un mot au milieu (dossier vide, accès refusé…) ; null pour l'enlever.</summary>
    public void Say(string? text) => _message.Text = text ?? "";

    /// <summary>Le contenu arrive : un court fondu, avec un petit pas de côté dans le sens de la navigation.</summary>
    public void Arrive(int direction)
    {
        var move = new TranslateTransform();
        _surface.RenderTransform = move;
        Motion.Run(_surface, OpacityProperty, Motion.Fade, 1, from: 0);
        if (direction != 0 && !Theme.NoSpring) Motion.Run(move, TranslateTransform.XProperty, Motion.Enter, 0, from: 18 * direction);
    }

    public void SelectNames(IEnumerable<string> paths, bool focus = true)
    {
        var set = paths.ToHashSet(StringComparer.OrdinalIgnoreCase);
        int first = -1;
        for (int i = 0; i < Items.Count; i++)
        {
            bool on = set.Contains(Items[i].Path);
            if (on && first < 0) { first = i; Selection.Only(i); }
            else if (on) Items[i].Selected = true;
        }
        if (first >= 0) Reveal(first);
        Changed();
    }

    public void SelectAll() { Selection.All(); Changed(); }

    private void Changed() { _surface.RedrawChanged(); SelectionChanged?.Invoke(); }

    // ------------------------------------------------------------ place des éléments

    private FileLayout _layout;
    private double _offset;
    public double Offset => _offset;
    private double ViewHeight => _surface.ActualHeight;
    private double MaxOffset => Math.Max(0, _layout.Height - ViewHeight);

    public static readonly DependencyProperty SmoothProperty = DependencyProperty.Register("Smooth", typeof(double), typeof(FileView),
        new PropertyMetadata(0.0, (d, e) => ((FileView)d).Slide((double)e.NewValue)));
    private double _target;
    private bool _sliding;

    private void Relayout(bool all = true)
    {
        double w = Math.Max(1, _surface.ActualWidth);
        int first = Items.Count > 0 && _layout.Count > 0 ? _layout.Range(_offset, _offset + 1).first : 0;
        double into = _layout.Count > 0 && first < _layout.Count ? _offset - _layout.Cell(first).Top : 0;
        var old = _layout;
        // Plus d'infos : trois lignes sous le nom (grille), une deuxième ligne (liste). Disques : la place libre sous la jauge.
        double cellW = Math.Max(IconSize + 36, _hasDisks ? 180 : Details ? 156 : 0), cellH = IconSize + 54 + (Details ? 48 : _hasDisks ? 10 : 0);
        _layout = IsGrid ? new FileLayout(true, w, Items.Count, cellW, cellH, 12) : new FileLayout(false, w, Items.Count, w, Details ? 50 : 34, 6);
        _bar.ViewportSize = ViewHeight;
        _bar.LargeChange = Math.Max(1, ViewHeight * 0.9);
        _bar.Maximum = MaxOffset;
        _bar.Visibility = MaxOffset > 0 ? Visibility.Visible : Visibility.Collapsed;
        // Largeur ou taille changée : le premier élément visible le reste
        bool reflow = old.Count == _layout.Count && old.Count > 0 && (old.Columns != _layout.Columns || old.CellH != _layout.CellH || old.Grid != _layout.Grid);
        SetOffset(reflow && first < _layout.Count && _offset > 0 ? _layout.Cell(first).Top + into : _offset);
        if (all || old != _layout) _surface.Refresh(true);
        else _surface.RedrawChanged();
    }

    private void SetOffset(double y)
    {
        if (_sliding) { _sliding = false; BeginAnimation(SmoothProperty, null); }
        Place(y);
        _target = _offset;
    }

    private void Place(double y)
    {
        _offset = Math.Clamp(y, 0, MaxOffset);
        _bar.Value = _offset;
        _surface.Refresh(false);
    }

    private void Slide(double y) { if (_sliding) Place(y); }

    private void ScrollTo(double y)
    {
        y = Math.Clamp(y, 0, MaxOffset);
        if (Theme.NoAnimation) { SetOffset(y); return; }
        double from = _offset;
        _target = y;
        _sliding = true;
        var a = Motion.To(Motion.Enter with { Ms = 170 }, y, from);
        a.Completed += (_, _) => { if (_sliding && Math.Abs(_target - y) < 0.5) SetOffset(y); };
        BeginAnimation(SmoothProperty, a);
    }

    public void Reveal(int i)
    {
        if (i < 0 || i >= _layout.Count) return;
        var c = _layout.Cell(i);
        double y = _sliding ? _target : _offset;
        if (c.Top < y) ScrollTo(c.Top - _layout.Pad);
        else if (c.Bottom > y + ViewHeight) ScrollTo(c.Bottom - ViewHeight + _layout.Pad);
    }

    /// <summary>La place d'un élément dans ce contrôle (pour y poser la case de renommage).</summary>
    public Rect PlaceOf(int i)
    {
        var c = _layout.Cell(i);
        c.Offset(0, -_offset + _surface.TranslatePoint(new Point(), this).Y);
        return c;
    }

    /// <summary>La place du nom dans la cellule (renommage).</summary>
    public Rect NamePlace(int i)
    {
        var c = PlaceOf(i);
        return IsGrid ? new Rect(c.X + 4, c.Y + IconSize + 10, c.Width - 8, 28) : new Rect(c.X + NameLeft - 4, c.Y + (Details ? 2 : 3), Math.Max(120, NameWidth(c.Width) - NameLeft), 28);
    }

    /// <summary>Où commence le nom dans une ligne de la liste.</summary>
    private double NameLeft => Details ? 46 : 40;

    public FileEntry? At(Point p)
    {
        int i = IndexAt(p);
        return i < 0 ? null : Items[i];
    }

    private int IndexAt(Point inView)
    {
        var p = TranslatePoint(inView, _surface);
        if (p.Y < 0 || p.X > _surface.ActualWidth - (_bar.IsVisible ? _bar.ActualWidth : 0)) return -1;
        int i = _layout.IndexAt(p.X, p.Y + _offset);
        if (i < 0) return -1;
        // Dans la grille, l'espace entre deux éléments est du vide : on peut y commencer un cadre de sélection
        var c = _layout.Cell(i);
        c.Inflate(-6, -4);
        return !IsGrid || c.Contains(new Point(p.X, p.Y + _offset)) ? i : -1;
    }

    // ------------------------------------------------------------ colonnes de la liste

    private const double DateW = 170, TypeW = 180, SizeW = 90;
    private static bool ShowType(double w) => w > 760;
    private static bool ShowDate(double w) => w > 520;
    private static double NameWidth(double w) => Math.Max(80, w - 16 - SizeW - (ShowDate(w) ? DateW : 0) - (ShowType(w) ? TypeW : 0));

    private void BuildHeader()
    {
        _header.Visibility = IsGrid ? Visibility.Collapsed : Visibility.Visible;
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();
        if (IsGrid) return;
        double w = ActualWidth;
        void Column(string text, string by, double width)
        {
            _header.ColumnDefinitions.Add(new ColumnDefinition { Width = width > 0 ? new GridLength(width) : new GridLength(1, GridUnitType.Star) });
            var content = new StackPanel { Orientation = Orientation.Horizontal };
            content.Children.Add(new TextBlock { Text = T(text), FontSize = 12, Opacity = SortBy == by ? 1 : 0.6 });
            if (SortBy == by) content.Children.Add(new TextBlock { Text = Descending ? "\uE70D" : "\uE70E", FontFamily = (FontFamily)FindResource("IconFont"), FontSize = 8, Margin = new Thickness(6, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Style = (Style)FindResource("Flat"), Content = content, Padding = new Thickness(8, 4, 8, 4),
                // Au-dessus du texte des lignes : la taille est calée à droite (voir DrawRow)
                HorizontalAlignment = by == FileSort.Size ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = by == FileSort.Size ? new Thickness(0, 0, 12, 0) : new Thickness(width > 0 ? -14 : 6, 0, 0, 0) };
            b.Click += (_, _) => SortAsked?.Invoke(by);
            SetColumn(b, _header.ColumnDefinitions.Count - 1);
            _header.Children.Add(b);
        }
        Column("Nom", FileSort.Name, 0);
        if (ShowDate(w)) Column("Modifié", FileSort.Date, DateW);
        if (ShowType(w)) Column("Type", FileSort.Type, TypeW);
        Column("Taille", FileSort.Size, SizeW);
        _headerFor = (ShowDate(w), ShowType(w));
    }
    private (bool, bool) _headerFor;

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        if (!IsGrid && _headerFor != (ShowDate(ActualWidth), ShowType(ActualWidth))) BuildHeader();
    }

    // ------------------------------------------------------------ dessin

    public void Redraw() => _surface.Refresh(true);

    private void OnReady(IReadOnlyCollection<FileEntry> ready)
    {
        // Une icône de type sert à plusieurs fichiers : on redessine ce qui attend encore son image
        _surface.RedrawWaiting(ready);
    }

    private int _hover = -1, _drop = -1;
    private Rect? _band;

    /// <summary>L'élément sous un glisser-déposer (éclairé), ou -1.</summary>
    public void ShowDrop(int i)
    {
        if (i == _drop) return;
        int old = _drop;
        _drop = i;
        _surface.Redraw(old);
        _surface.Redraw(i);
    }

    public int FolderAt(Point p) { int i = IndexAt(p); return i >= 0 && Items[i].IsFolder ? i : -1; }

    private sealed class Surface : FrameworkElement
    {
        private readonly FileView _v;
        private readonly ContainerVisual _root = new();
        private readonly TranslateTransform _scroll = new();
        private readonly Dictionary<int, Cell> _cells = new();
        private readonly Stack<Cell> _spare = new();
        private readonly DrawingVisual _bandVisual = new();
        private volatile FileEntry[] _shown = Array.Empty<FileEntry>();
        private static readonly Dictionary<string, string> Types = new();

        private sealed class Cell : DrawingVisual { public FileEntry? Entry; public bool Waiting; public (bool, bool, bool, bool, bool) Look; }

        /// <summary>Ce qui change l'aspect d'un élément sans changer le fichier.</summary>
        private (bool, bool, bool, bool, bool) LookOf(int i, FileEntry e) => (e.Selected, e.Cut, i == _v.Selection.Focus, i == _v._hover, i == _v._drop);

        public Surface(FileView v)
        {
            _v = v;
            ClipToBounds = true;
            IsHitTestVisible = false; // c'est FileView qui reçoit la souris
            _root.Transform = _scroll;
            AddVisualChild(_root);
            AddVisualChild(_bandVisual);
            RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.HighQuality);
        }

        protected override int VisualChildrenCount => 2;
        protected override Visual GetVisualChild(int i) => i == 0 ? _root : _bandVisual;

        /// <summary>Met en place les éléments visibles ; <paramref name="all"/> : redessine aussi ceux déjà là.</summary>
        public void Refresh(bool all)
        {
            var (first, end) = _v._layout.Range(_v._offset, _v._offset + ActualHeight);
            _scroll.Y = -Math.Round(_v._offset);
            foreach (var i in _cells.Keys.Where(i => i < first || i >= end || i >= _v.Items.Count).ToList())
            {
                var gone = _cells[i];
                _cells.Remove(i);
                _root.Children.Remove(gone);
                gone.Entry = null;
                using (gone.RenderOpen()) { } // lâche les images
                if (_spare.Count < 64) _spare.Push(gone);
            }
            bool changed = false;
            // Avant de dessiner : les fils des miniatures et des infos demandent aussitôt si l'élément est à l'écran
            void Now() { if (!changed) _shown = _v.Items.Skip(first).Take(end - first).ToArray(); changed = true; }
            for (int i = first; i < end && i < _v.Items.Count; i++)
            {
                if (_cells.TryGetValue(i, out var c)) { if (all || c.Entry != _v.Items[i]) { Now(); Draw(i, c); } continue; }
                c = _spare.Count > 0 ? _spare.Pop() : new Cell();
                _cells[i] = c;
                _root.Children.Add(c);
                Now();
                Draw(i, c);
            }
            if (_shown.Length != _cells.Count) _shown = _cells.Values.Select(c => c.Entry!).ToArray();
            DrawBand();
        }

        public void Redraw(int i) { if (_cells.TryGetValue(i, out var c) && i < _v.Items.Count) Draw(i, c); }

        /// <summary>Redessine seulement les éléments dont l'aspect a changé (sélection, élément courant).</summary>
        public void RedrawChanged()
        {
            _shown = _cells.Keys.Where(i => i < _v.Items.Count).Select(i => _v.Items[i]).ToArray();
            foreach (var (i, c) in _cells) if (i < _v.Items.Count && (c.Entry != _v.Items[i] || c.Look != LookOf(i, _v.Items[i]))) Draw(i, c);
        }

        public void RedrawWaiting(IReadOnlyCollection<FileEntry> ready)
        {
            var set = ready.ToHashSet();
            foreach (var (i, c) in _cells) if (i < _v.Items.Count && (c.Waiting || c.Entry != null && set.Contains(c.Entry))) Draw(i, c);
        }

        private void Draw(int i, Cell cell)
        {
            var e = _v.Items[i];
            cell.Entry = e;
            cell.Look = LookOf(i, e);
            var r = _v._layout.Cell(i);
            double dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            using var dc = cell.RenderOpen();
            double radius = ((CornerRadius)FindResource("ItemRadius")).TopLeft + 2;
            var box = r; box.Inflate(_v.IsGrid ? -4 : -6, _v.IsGrid ? -3 : -1);
            Brush? back = i == _v._drop ? (Brush)FindResource("AccentSoft") : e.Selected ? (Brush)FindResource("AccentHover") : i == _v._hover ? (Brush)FindResource("Hover") : null;
            bool focus = i == _v.Selection.Focus && _v.IsKeyboardFocused;
            Pen? edge = i == _v._drop || e.Selected ? new Pen((Brush)FindResource("Accent"), 1) : focus ? new Pen((Brush)FindResource("GlassBorder"), 1) : null;
            if (e.Selected && !_v.IsKeyboardFocusWithin) edge = null;
            if (back != null || edge != null) dc.DrawRoundedRectangle(back, edge, box, radius, radius);
            if (e.Cut || e.IsHidden) dc.PushOpacity(0.5);
            if (_v.IsGrid) DrawTile(dc, cell, e, r, dpi); else DrawRow(dc, cell, e, r, dpi);
            if (e.Cut || e.IsHidden) dc.Pop();
        }

        /// <summary>Encore à l'écran ? Demandé par le fil des miniatures.</summary>
        private bool StillShown(FileEntry e) => Array.IndexOf(_shown, e) >= 0;

        private void DrawImage(DrawingContext dc, Cell cell, FileEntry e, Rect room, double dpi)
        {
            int px = Bucket(room.Width * dpi);
            var img = FileThumbs.Get(e, px, () => StillShown(e));
            cell.Waiting = img == null;
            if (img == null) return;
            double k = Math.Min(room.Width / img.Width, room.Height / img.Height);
            double w = img.Width * k, h = img.Height * k;
            dc.DrawImage(img, new Rect(Math.Round(room.X + (room.Width - w) / 2), Math.Round(room.Y + (room.Height - h) / 2), w, h));
        }

        /// <summary>Quelques tailles fixes : une légère différence de zoom réutilise les mêmes images.</summary>
        private static int Bucket(double px) => px <= 24 ? 24 : px <= 32 ? 32 : px <= 48 ? 48 : px <= 96 ? 96 : px <= 160 ? 160 : 256;

        private FormattedText Text(string s, double size, double width, int lines, double dpi, double opacity = 1, TextAlignment align = TextAlignment.Left)
        {
            var brush = opacity >= 1 ? (Brush)FindResource("TextMain") : (Brush)FindResource("TextDim");
            return new FormattedText(s, Culture, FlowDirection.LeftToRight, new Typeface((FontFamily)FindResource("UiFont"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal), size, brush, dpi)
            { MaxTextWidth = Math.Max(1, width), MaxLineCount = lines, Trimming = TextTrimming.CharacterEllipsis, TextAlignment = align };
        }

        private void DrawTile(DrawingContext dc, Cell cell, FileEntry e, Rect r, double dpi)
        {
            double s = _v.IconSize;
            DrawImage(dc, cell, e, new Rect(r.X + (r.Width - s) / 2, r.Y + 8, s, s), dpi);
            bool detail = e.Detail != null || e.Used != null;
            var name = Text(e.Label, 12.5, r.Width - 16, detail && !_v.Details || e.Used != null ? 1 : 2, dpi, align: TextAlignment.Center);
            double y = r.Y + s + 13;
            dc.DrawText(name, new Point(r.X + 8, y));
            if (e.Used is double used)
            {
                var track = new Rect(r.X + r.Width / 2 - 40, y + 20, 80, 4);
                dc.DrawRoundedRectangle((Brush)FindResource("Pressed"), null, track, 2, 2);
                track.Width = Math.Max(4, track.Width * Math.Clamp(used, 0, 1));
                dc.DrawRoundedRectangle(used > 0.9 ? Full : (Brush)FindResource("Accent"), null, track, 2, 2);
                if (e.Detail != null) dc.DrawText(Text(e.Detail, 11, r.Width - 16, 1, dpi, 0.6, TextAlignment.Center), new Point(r.X + 8, y + 28));
            }
            else if (_v.Details)
            {
                y += name.Height + 2;
                string more = FileDetails.Get(e, () => StillShown(e));
                foreach (var line in new[] { e.Detail ?? (e.IsPlace ? "" : TypeOf(e)), FileRules.Join(e.IsFolder ? null : FileRules.SizeText(e.Size), more), FileRules.DateText(e.Modified, DateTime.Now) })
                {
                    if (line.Length == 0) continue;
                    dc.DrawText(Text(line, 11, r.Width - 16, 1, dpi, 0.6, TextAlignment.Center), new Point(r.X + 8, y));
                    y += 15;
                }
            }
            else if (e.Detail != null) dc.DrawText(Text(e.Detail, 11, r.Width - 16, 1, dpi, 0.6, TextAlignment.Center), new Point(r.X + 8, y + 18));
        }

        private static readonly Brush Full = Frozen(Color.FromRgb(0xF2, 0x6D, 0x6D));
        private static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }

        private void DrawRow(DrawingContext dc, Cell cell, FileEntry e, Rect r, double dpi)
        {
            double w = r.Width + 12;
            bool two = _v.Details && e.Used == null;
            double icon = _v.Details ? 28 : 22;
            DrawImage(dc, cell, e, new Rect(r.X + 8, r.Y + (r.Height - icon) / 2, icon, icon), dpi);
            void Put(string s, double x, double width, double opacity, TextAlignment align = TextAlignment.Left)
            {
                if (s.Length == 0) return;
                var t = Text(s, opacity >= 1 ? 13 : 12, width, 1, dpi, opacity, align);
                dc.DrawText(t, new Point(x, r.Y + (r.Height - t.Height) / 2));
            }
            if (e.IsPlace && e.Detail != null)
            {
                // Un disque n'a ni date ni type : sa place libre prend toute la moitié droite
                Put(e.Label, r.X + _v.NameLeft, w / 2 - _v.NameLeft, 1);
                Put(e.Detail, r.X + w / 2, w / 2 - 26, 0.6, TextAlignment.Right);
                return;
            }
            double name = NameWidth(w);
            if (!two) Put(e.Label, r.X + _v.NameLeft, name - _v.NameLeft - 8, 1);
            else
            {
                // La deuxième ligne dit ce qui n'est pas déjà dans les colonnes
                bool type = ShowType(w), date = ShowDate(w);
                string under = FileRules.Join(type ? null : e.Detail, type && e.Detail == null || e.IsPlace ? null : TypeOf(e), FileDetails.Get(e, () => StillShown(e)),
                    !date ? FileRules.DateText(e.Modified, DateTime.Now) : e.Created.Year < 1990 ? null : T("créé : {0}", FileRules.DateText(e.Created, DateTime.Now)));
                dc.DrawText(Text(e.Label, 13, name - _v.NameLeft - 8, 1, dpi), new Point(r.X + _v.NameLeft, r.Y + 7));
                if (under.Length > 0) dc.DrawText(Text(under, 11, name - _v.NameLeft - 8, 1, dpi, 0.6), new Point(r.X + _v.NameLeft, r.Y + 27));
            }
            double at = r.Right - SizeW;
            if (!e.IsFolder) Put(FileRules.SizeText(e.Size), at, SizeW - 14, 0.6, TextAlignment.Right);
            if (ShowType(w)) { at -= TypeW; Put(e.Detail ?? TypeOf(e), at, TypeW - 12, 0.6); }
            if (ShowDate(w)) { at -= DateW; Put(FileRules.DateText(e.Modified, DateTime.Now), at, DateW - 12, 0.6); }
        }

        internal static string TypeOf(FileEntry e)
        {
            string key = e.IsFolder ? "/" : e.Ext;
            if (!Types.TryGetValue(key, out var t)) Types[key] = t = Native.ShellFiles.TypeName(e.IsFolder ? "x" : "x" + e.Ext, e.IsFolder);
            return t;
        }

        public void DrawBand()
        {
            using var dc = _bandVisual.RenderOpen();
            if (_v._band is not Rect b) return;
            b.Offset(0, -_v._offset);
            dc.DrawRoundedRectangle((Brush)FindResource("AccentHover"), new Pen((Brush)FindResource("Accent"), 1), b, 3, 3);
        }

        public IEnumerable<int> Visible => _cells.Keys.OrderBy(i => i);
    }

    /// <summary>« Image PNG », « Dossier de fichiers »…</summary>
    public static string TypeOf(FileEntry e) => Surface.TypeOf(e);

    // ------------------------------------------------------------ souris

    private Point _down;
    private int _downAt = -1;
    private bool _pressed, _keepSelection;
    private HashSet<FileEntry>? _bandBefore;
    private Point _bandFrom; // en coordonnées du contenu

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) { ZoomAsked?.Invoke(Math.Sign(e.Delta)); return; }
        ScrollTo((_sliding ? _target : _offset) - e.Delta * 0.9);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        if (e.OriginalSource is DependencyObject o && (IsUnder(o, _bar) || IsUnder(o, _header))) return;
        Focus();
        var p = e.GetPosition(this);
        int i = IndexAt(p);
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        if (e.ChangedButton == MouseButton.Middle) { if (i >= 0) OpenAside?.Invoke(Items[i]); e.Handled = true; return; }
        if (e.ChangedButton == MouseButton.Right)
        {
            if (i < 0 || !Items[i].Selected) { Selection.Click(i, false, false); Changed(); }
            e.Handled = true;
            return; // le menu s'ouvre au relâchement, comme partout dans Windows
        }
        if (e.ChangedButton != MouseButton.Left) return;
        e.Handled = true;
        if (e.ClickCount == 2 && i >= 0) { _pressed = false; Open?.Invoke(Items[i]); return; }
        (_down, _downAt, _pressed) = (p, i, true);
        _keepSelection = i >= 0 && Items[i].Selected && !ctrl && !shift; // on va peut-être emmener toute la sélection
        if (!_keepSelection) { Selection.Click(i, ctrl, shift); Changed(); }
        if (i < 0)
        {
            var c = TranslatePoint(p, _surface);
            _bandFrom = new Point(c.X, c.Y + _offset);
            _bandBefore = ctrl || shift ? Items.Where(x => x.Selected).ToHashSet() : new();
        }
        CaptureMouse();
    }

    private static bool IsUnder(DependencyObject o, DependencyObject parent)
    {
        for (DependencyObject? d = o; d != null; d = d is Visual ? VisualTreeHelper.GetParent(d) : null) if (d == parent) return true;
        return false;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var p = e.GetPosition(this);
        if (_pressed && e.LeftButton == MouseButtonState.Pressed)
        {
            if (_bandBefore != null) { Band(p); return; }
            if (_downAt >= 0 && (Math.Abs(p.X - _down.X) > 5 || Math.Abs(p.Y - _down.Y) > 5))
            {
                _pressed = false;
                ReleaseMouseCapture();
                DragStarted?.Invoke();
            }
            return;
        }
        SetHover(IndexAt(p));
    }

    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); SetHover(-1); }

    private void SetHover(int i)
    {
        if (i == _hover) return;
        int old = _hover;
        _hover = i;
        _surface.Redraw(old);
        _surface.Redraw(i);
        // Nom coupé : le nom entier en bulle
        ToolTip = i >= 0 && Items[i].Label.Length > (IsGrid ? 26 : 60) ? Items[i].Label : null;
    }

    private void Band(Point p)
    {
        var c = TranslatePoint(p, _surface);
        var to = new Point(Math.Clamp(c.X, 0, _surface.ActualWidth), Math.Clamp(c.Y, -2, ViewHeight + 2) + _offset);
        _band = new Rect(_bandFrom, to);
        Selection.Band(_bandBefore!, _layout.Inside(_band.Value));
        _surface.Refresh(true);
        // Souris au-delà du bord : la liste défile tant qu'elle y reste
        _autoScroll.IsEnabled = c.Y < 0 || c.Y > ViewHeight;
    }

    private void AutoScroll()
    {
        if (_bandBefore == null || !_pressed) { _autoScroll.Stop(); return; }
        double y = TranslatePoint(Mouse.GetPosition(this), _surface).Y;
        SetOffset(_offset + (y < 0 ? y : y - ViewHeight) * 0.3);
        Band(Mouse.GetPosition(this));
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);
        if (e.ChangedButton == MouseButton.Right && !(e.OriginalSource is DependencyObject o && (IsUnder(o, _bar) || IsUnder(o, _header))))
        {
            e.Handled = true;
            MenuAsked?.Invoke(At(e.GetPosition(this)));
            return;
        }
        if (e.ChangedButton != MouseButton.Left || !_pressed) return;
        // Simple clic dans une sélection de plusieurs : elle se réduit à l'élément cliqué
        if (_keepSelection && _downAt >= 0 && _downAt < Items.Count) { Selection.Only(_downAt); Changed(); }
        else if (_bandBefore != null) SelectionChanged?.Invoke();
        EndPress();
        ReleaseMouseCapture();
        e.Handled = true;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e) { base.OnLostMouseCapture(e); EndPress(); }

    private void EndPress()
    {
        _pressed = false;
        _bandBefore = null;
        _autoScroll.Stop();
        if (_band == null) return;
        _band = null;
        _surface.DrawBand();
    }

    // ------------------------------------------------------------ clavier

    private string _typed = "";
    private long _typedAt;
    /// <summary>On est en train d'écrire un nom : l'espace en fait partie.</summary>
    public bool Typing => _typed.Length > 0 && Environment.TickCount64 - _typedAt < 900;

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || (Keyboard.Modifiers & ModifierKeys.Alt) != 0 || e.OriginalSource is TextBox) return;
        bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0, shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
        int page = Math.Max(1, (int)(ViewHeight / _layout.CellH) - 1), at = Selection.Focus;
        int to = e.Key switch
        {
            Key.Left => _layout.Step(at, -1, 0),
            Key.Right => _layout.Step(at, 1, 0),
            Key.Up => _layout.Step(at, 0, -1),
            Key.Down => _layout.Step(at, 0, 1),
            Key.PageUp => _layout.Step(at, 0, -page),
            Key.PageDown => _layout.Step(at, 0, page),
            Key.Home => Items.Count > 0 ? 0 : -1,
            Key.End => Items.Count - 1,
            _ => -2,
        };
        if (to == -2) return;
        e.Handled = true;
        if (to < 0) return;
        Selection.Click(to, ctrl && shift, shift);
        Reveal(to);
        Changed();
    }

    protected override void OnTextInput(TextCompositionEventArgs e)
    {
        base.OnTextInput(e);
        if (e.Handled || e.Text.Length == 0 || char.IsControl(e.Text[0]) || e.OriginalSource is TextBox) return;
        long now = Environment.TickCount64;
        _typed = now - _typedAt < 900 ? _typed + e.Text : e.Text;
        _typedAt = now;
        int i = Selection.Find(_typed);
        if (i < 0) return;
        Selection.Only(i);
        Reveal(i);
        Changed();
        e.Handled = true;
    }

    // ------------------------------------------------------------ lecteurs d'écran (seulement ce qui est visible)

    protected override AutomationPeer OnCreateAutomationPeer() => new ViewPeer(this);

    private sealed class ViewPeer(FileView v) : FrameworkElementAutomationPeer(v), ISelectionProvider
    {
        private readonly Dictionary<FileEntry, ItemPeer> _items = new();
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.List;
        protected override string GetClassNameCore() => nameof(FileView);
        public override object? GetPattern(PatternInterface p) => p == PatternInterface.Selection ? this : base.GetPattern(p);
        public bool CanSelectMultiple => true;
        public bool IsSelectionRequired => false;
        public IRawElementProviderSimple[] GetSelection() => Children().Where(c => c.Entry.Selected).Select(c => ProviderFromPeer(c)).ToArray();

        private List<ItemPeer> Children()
        {
            var shown = v._surface.Visible.Where(i => i < v.Items.Count).Select(i => (i, e: v.Items[i])).ToList();
            foreach (var gone in _items.Keys.Except(shown.Select(s => s.e)).ToList()) _items.Remove(gone);
            var list = new List<ItemPeer>();
            foreach (var (i, e) in shown)
            {
                if (!_items.TryGetValue(e, out var p)) _items[e] = p = new ItemPeer(v, this, e);
                p.Index = i;
                list.Add(p);
            }
            return list;
        }
        protected override List<AutomationPeer> GetChildrenCore() => Children().Cast<AutomationPeer>().ToList();
        internal IRawElementProviderSimple Provider => ProviderFromPeer(this);
    }

    private sealed class ItemPeer(FileView v, ViewPeer owner, FileEntry e) : AutomationPeer, ISelectionItemProvider, IInvokeProvider
    {
        public readonly FileEntry Entry = e;
        public int Index;
        public override object? GetPattern(PatternInterface p) => p is PatternInterface.SelectionItem or PatternInterface.Invoke ? this : null;
        public bool IsSelected => Entry.Selected;
        public IRawElementProviderSimple SelectionContainer => owner.Provider;
        public void Select() { v.Selection.Only(Index); v.Reveal(Index); v.Changed(); }
        public void AddToSelection() { Entry.Selected = true; v.Changed(); }
        public void RemoveFromSelection() { Entry.Selected = false; v.Changed(); }
        public void Invoke() => v.Dispatcher.BeginInvoke(() => v.Open?.Invoke(Entry));
        protected override Rect GetBoundingRectangleCore() { var r = v.PlaceOf(Index); return new Rect(v.PointToScreen(r.TopLeft), v.PointToScreen(r.BottomRight)); }
        protected override string GetNameCore() => Entry.Label;
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.ListItem;
        protected override string GetClassNameCore() => "File";
        protected override string GetAutomationIdCore() => "";
        protected override string GetAcceleratorKeyCore() => "";
        protected override string GetAccessKeyCore() => "";
        protected override string GetHelpTextCore() => TypeOf(Entry);
        protected override string GetItemStatusCore() => "";
        protected override string GetItemTypeCore() => "";
        protected override Point GetClickablePointCore() { var r = GetBoundingRectangleCore(); return new Point(r.X + r.Width / 2, r.Y + r.Height / 2); }
        protected override AutomationPeer? GetLabeledByCore() => null;
        protected override List<AutomationPeer>? GetChildrenCore() => null;
        protected override AutomationOrientation GetOrientationCore() => AutomationOrientation.None;
        protected override bool HasKeyboardFocusCore() => v.IsKeyboardFocused && v.Selection.Focus == Index;
        protected override bool IsContentElementCore() => true;
        protected override bool IsControlElementCore() => true;
        protected override bool IsEnabledCore() => true;
        protected override bool IsKeyboardFocusableCore() => true;
        protected override bool IsOffscreenCore() => false;
        protected override bool IsPasswordCore() => false;
        protected override bool IsRequiredForFormCore() => false;
        protected override void SetFocusCore() { v.Focus(); Select(); }
    }
}
