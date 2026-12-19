using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using Nacre.Services;

namespace Nacre.Views;

/// <summary>
/// Le cadre « verre » d'un widget posé sur le bureau, avec ses commandes de mise en place.
/// La largeur et la hauteur se choisissent librement en tirant le bord droit, le bord du bas ou le coin :
/// le contenu choisit la mise en page qui va le mieux, puis grandit ou rétrécit pour remplir le widget.
/// </summary>
public sealed class WidgetHost : Grid
{
    public Widget Widget { get; }
    public WidgetConfig Config => Widget.Config;

    private readonly Glass _glass;
    private readonly Border _content;
    private readonly Border _outline, _shadow;
    private readonly Button _remove;
    private readonly Border _grip, _edgeRight, _edgeBottom;
    private readonly Viewbox _zoom;
    private readonly WidgetKind _kind;

    /// <summary>On tire un bord : nouvelle taille voulue (l'hôte vérifie la place), puis fin du geste.</summary>
    public event Action<WidgetHost, Size>? Resizing;
    public event Action<WidgetHost>? Resized;

    public event Action<WidgetHost>? RemoveRequested;

    public const double MinW = 150, MinH = 120, MaxW = 1100, MaxH = 820;
    private const double Pad = 18;

    public WidgetHost(Widget widget)
    {
        Widget = widget;
        _kind = Widget.KindOf(widget.Config.Type)!;
        // Ombre sur un calque à part : posée sur le widget entier, elle flouterait son contenu
        _shadow = new Border
        {
            CornerRadius = new CornerRadius(26), Background = new SolidColorBrush(Color.FromArgb(0xC0, 0, 0, 0)), IsHitTestVisible = false,
            Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 8, Direction = 270, Opacity = 0.32 },
        };
        Glass.Track(_shadow);
        Children.Add(_shadow);
        _content = new Border { Padding = new Thickness(Pad) };
        // Le contenu est mis en page à une taille de référence puis agrandi ou réduit d'un bloc (texte net à toute taille)
        _zoom = new Viewbox { Stretch = Stretch.Fill, Child = _content };
        _glass = new Glass { CornerRadius = 26, Body = _zoom };
        Children.Add(_glass);
        Loaded += (_, _) => { Services.Theme.Changed += OnTheme; OnTheme(); };
        Unloaded += (_, _) => Services.Theme.Changed -= OnTheme;

        _outline = new Border
        {
            CornerRadius = new CornerRadius(26), BorderThickness = new Thickness(2.5),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255)), Visibility = Visibility.Collapsed, IsHitTestVisible = false,
        };
        Children.Add(_outline);

        _remove = new Button
        {
            Style = (Style)Application.Current.Resources["Flat"], Width = 30, Height = 30, Margin = new Thickness(-9, -9, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, ToolTip = T("Retirer le widget"),
            Visibility = Visibility.Collapsed,
            Content = new Border
            {
                Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x3D, 0x48)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255)), BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            },
        };
        _remove.Click += (_, _) => RemoveRequested?.Invoke(this);
        Children.Add(_remove);

        // Bords à tirer (mode disposition) : à droite pour la largeur, en bas pour la hauteur, le coin pour les deux
        _edgeRight = new Border
        {
            Width = 14, Margin = new Thickness(0, 30, -7, 30), HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Transparent,
            Cursor = Cursors.SizeWE, Visibility = Visibility.Collapsed,
            Child = new Border { Width = 4, Height = 34, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), VerticalAlignment = VerticalAlignment.Center },
        };
        _edgeBottom = new Border
        {
            Height = 14, Margin = new Thickness(30, 0, 30, -7), VerticalAlignment = VerticalAlignment.Bottom, Background = Brushes.Transparent,
            Cursor = Cursors.SizeNS, Visibility = Visibility.Collapsed,
            Child = new Border { Height = 4, Width = 34, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(Color.FromArgb(0xB0, 255, 255, 255)), HorizontalAlignment = HorizontalAlignment.Center },
        };
        _grip = new Border
        {
            Width = 30, Height = 30, CornerRadius = new CornerRadius(15), Margin = new Thickness(0, 0, -9, -9),
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Background = new SolidColorBrush(Color.FromRgb(0x3A, 0x3D, 0x48)), BorderBrush = new SolidColorBrush(Color.FromArgb(0x80, 255, 255, 255)), BorderThickness = new Thickness(1),
            Cursor = Cursors.SizeNWSE, ToolTip = T("Tirer pour changer la taille (Maj : garder les proportions)"), Visibility = Visibility.Collapsed,
            Child = new TextBlock { Text = "", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 12, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        Drag(_edgeRight, width: true, height: false);
        Drag(_edgeBottom, width: false, height: true);
        Drag(_grip, width: true, height: true);
        Children.Add(_edgeRight);
        Children.Add(_edgeBottom);
        Children.Add(_grip);

        widget.ContentChanged += () => Rebuild();
        Normalize();
        ApplySize();
    }

    /// <summary>Un bord qu'on tire : la taille suit la souris en direct.</summary>
    private void Drag(Border handle, bool width, bool height)
    {
        Point start = default;
        Size from = default;
        handle.MouseLeftButtonDown += (_, e) =>
        {
            StopTween();
            start = e.GetPosition(Parent as IInputElement ?? this);
            from = PixelSize;
            handle.CaptureMouse();
            e.Handled = true;
        };
        handle.MouseMove += (_, e) =>
        {
            if (!handle.IsMouseCaptured) return;
            var p = e.GetPosition(Parent as IInputElement ?? this);
            double w = width ? from.Width + p.X - start.X : from.Width;
            double h = height ? from.Height + p.Y - start.Y : from.Height;
            // Maj : on garde les proportions de départ
            if (width && height && Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
            {
                double k = Math.Max(w / from.Width, h / from.Height);
                w = from.Width * k;
                h = from.Height * k;
            }
            var s = new Size(Math.Round(Math.Clamp(w, MinW, MaxW)), Math.Round(Math.Clamp(h, MinH, MaxH)));
            if (s != PixelSize) Resizing?.Invoke(this, s);
            e.Handled = true;
        };
        handle.MouseLeftButtonUp += (_, e) => { if (handle.IsMouseCaptured) { handle.ReleaseMouseCapture(); Resized?.Invoke(this); } e.Handled = true; };
    }

    /// <summary>Anciens réglages (format + agrandissement) : on les traduit en largeur et hauteur.</summary>
    private void Normalize()
    {
        if (Config.W > 0 && Config.H > 0) return;
        var b = Widget.SizeOf(Config.Size);
        double k = Math.Clamp(Config.Scale <= 0 ? 1 : Config.Scale, 0.6, 2.2);
        Config.W = Math.Round(b.Width * k);
        Config.H = Math.Round(b.Height * k);
    }

    public Size PixelSize => new(Config.W, Config.H);

    /// <summary>Échelle du contenu par rapport à sa mise en page de référence.</summary>
    public double Scale { get; private set; } = 1;

    private string? _builtLayout;
    private Size _builtRoom;

    /// <summary>Applique la taille choisie : mise en page, échelle du contenu, arrondis ; reconstruit si besoin.</summary>
    public void ApplySize()
    {
        double w = Config.W, h = Config.H;
        Width = w;
        Height = h;
        string layout = Widget.LayoutFor(_kind, w, h);
        var r = Widget.SizeOf(layout);
        // Le contenu garde au moins sa taille de référence dans les deux sens, et ne grossit que jusqu'à 1,4 fois :
        // au-delà, la place en plus sert à montrer plus de choses (plus de jours, de jeux, de villes…)
        Scale = Math.Clamp(Math.Min(w / r.Width, h / r.Height), 0.55, 1.4);
        double bw = w / Scale, bh = h / Scale;
        _content.Width = bw;
        _content.Height = bh;
        Config.Size = layout;
        var room = new Size(bw - 2 * Pad, bh - 2 * Pad);
        Widget.Room = room;
        double radius = 26 * Math.Clamp(Scale, 0.8, 1.4);
        _glass.CornerRadius = radius;
        UpdateRadius();
        // On ne redessine le contenu que quand sa mise en page change ou qu'assez de place s'est libérée
        if (layout != _builtLayout || Math.Abs(room.Width - _builtRoom.Width) >= 24 || Math.Abs(room.Height - _builtRoom.Height) >= 24)
            Rebuild(fade: _builtLayout != null && layout != _builtLayout);
    }

    private void UpdateRadius() => _shadow.CornerRadius = _outline.CornerRadius = new CornerRadius(26 * Math.Clamp(Scale, 0.8, 1.4) * Glass.Roundness);

    public void Rebuild(bool fade = false)
    {
        _builtLayout = Config.Size;
        _builtRoom = Widget.Room;
        FrameworkElement child;
        try { child = Widget.Build(); }
        catch (Exception ex) { App.Log(ex); child = new TextBlock { Text = T("Erreur du widget"), Foreground = Brushes.White }; }
        _content.Child = child;
        // Nouvelle mise en page : elle apparaît en fondu, sans à-coup
        if (fade) Motion.Run(child, OpacityProperty, Motion.Fade, 1, from: 0);
    }

    // ------------------------------------------------------------ changement de taille animé

    private Stopwatch? _tween;
    private Size _tweenFrom, _tweenTo;
    private Action? _tweenDone;

    /// <summary>Passe en douceur à une nouvelle taille (taille du menu, retour en arrière, alignement sur la grille).</summary>
    public void AnimateTo(Size target, Action? done = null)
    {
        StopTween();
        _tweenFrom = PixelSize;
        _tweenTo = target;
        _tweenDone = done;
        if (_tweenFrom == target) { done?.Invoke(); return; }
        if (Services.Theme.NoAnimation) { Config.W = target.Width; Config.H = target.Height; ApplySize(); done?.Invoke(); return; }
        _tween = Stopwatch.StartNew();
        CompositionTarget.Rendering += OnTweenFrame;
    }

    private void OnTweenFrame(object? sender, EventArgs e)
    {
        if (_tween == null) return;
        double t = Math.Min(1, _tween.Elapsed.TotalMilliseconds / Motion.Time(Motion.Settle).TotalMilliseconds);
        double k = Motion.Progress(Motion.Settle, t);
        Config.W = Math.Round(_tweenFrom.Width + (_tweenTo.Width - _tweenFrom.Width) * k, 1);
        Config.H = Math.Round(_tweenFrom.Height + (_tweenTo.Height - _tweenFrom.Height) * k, 1);
        if (t >= 1) { Config.W = _tweenTo.Width; Config.H = _tweenTo.Height; }
        ApplySize();
        if (t >= 1)
        {
            var done = _tweenDone;
            StopTween();
            done?.Invoke();
        }
    }

    private void StopTween()
    {
        if (_tween == null) return;
        CompositionTarget.Rendering -= OnTweenFrame;
        _tween = null;
        _tweenDone = null;
    }

    /// <summary>Arrondi choisi dans « Personnaliser » : l'ombre et le contour suivent le verre.</summary>
    private void OnTheme()
    {
        UpdateRadius();
        // Nouvelle couleur du thème : le widget se redessine avec elle
        var accent = Application.Current.Resources["Accent"];
        if (_accent != null && !ReferenceEquals(accent, _accent)) Rebuild();
        _accent = accent;
    }

    private object? _accent;

    /// <summary>Mode disposition : contour, bouton retirer, bords à tirer, contenu non cliquable (on peut le saisir partout).</summary>
    public void SetEditing(bool editing)
    {
        var v = editing ? Visibility.Visible : Visibility.Collapsed;
        _remove.Visibility = _grip.Visibility = _edgeRight.Visibility = _edgeBottom.Visibility = _outline.Visibility = v;
        _content.IsHitTestVisible = !editing;
        Background = editing ? Brushes.Transparent : null;
        Cursor = editing ? Cursors.SizeAll : null;
        SetInvalid(false);
    }

    /// <summary>En rouge quand la position visée chevauche quelque chose.</summary>
    public void SetInvalid(bool invalid)
    {
        _outline.BorderBrush = invalid
            ? new SolidColorBrush(Color.FromRgb(0xFF, 0x5A, 0x5A))
            : new SolidColorBrush(Color.FromArgb(0xCC, 255, 255, 255));
    }
}
