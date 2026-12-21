using System.Windows;
using System.Windows.Media.Animation;
using Nacre.Views;

namespace Nacre.Services;

/// <summary>La courbe d'un mouvement : ressort, arrivée douce, départ qui accélère, ou régulier (fondus).</summary>
public enum Curve { Spring, Out, In, InOut, Linear }

/// <summary>
/// Un mouvement du vocabulaire commun : sa durée de base et sa courbe. L'ambiance et le réglage « Animations »
/// s'y ajoutent tout seuls (voir <see cref="Motion"/>). <c>Motion.Grow with { Ms = 680 }</c> change seulement la durée.
/// </summary>
/// <param name="Damping">Ressort : amortissement (plus haut = moins de rebond).</param>
/// <param name="Frequency">Ressort : vitesse d'oscillation.</param>
public readonly record struct MotionStep(double Ms, Curve Curve, double Damping = 0, double Frequency = 0);

/// <summary>Le caractère des mouvements d'une ambiance.</summary>
/// <param name="Speed">Multiplie les durées (1 = comme Nacre).</param>
/// <param name="Steps">Mouvement saccadé en n images, sans rebond (0 = fluide).</param>
public sealed record MotionCharacter(string Id, string Name, double Speed, double Damping, double Frequency, int Steps = 0);

/// <summary>
/// Le vocabulaire d'animations de Nacre : tout ce qui bouge passe par ici, pour que les écrans bougent de la même façon,
/// suivent l'ambiance choisie et respectent le réglage « Animations » (normales, réduites, aucune).
/// <code>
/// Motion.Run(scale, ScaleTransform.ScaleXProperty, Motion.Pop, 1, from: 0.9);
/// Motion.Run(panel, UIElement.OpacityProperty, Motion.Fade, 0, then: Hide);
/// Motion.Follow(Motion.Pop); // si un verre flottant bouge avec
/// </code>
/// Hors de WPF (miniatures de fenêtres, SetWindowPos…) : <see cref="Progress"/> donne l'avancement de 0 à 1.
/// </summary>
public static class Motion
{
    // --- Ressorts ---
    /// <summary>Quelque chose de nouveau apparaît sur place (icône, volet, galerie).</summary>
    public static readonly MotionStep Pop = new(540, Curve.Spring, 6.8, 11.5);
    /// <summary>Une surface change de taille (dock, panneau, île).</summary>
    public static readonly MotionStep Grow = new(600, Curve.Spring, 7, 11);
    /// <summary>Quelque chose arrive depuis un bord (notifications).</summary>
    public static readonly MotionStep Arrive = new(520, Curve.Spring, 9, 12);
    /// <summary>Petit ajustement : survol, place d'un widget, changement de contenu.</summary>
    public static readonly MotionStep Settle = new(420, Curve.Spring, 8, 13);

    // --- Sans rebond ---
    /// <summary>Entrée discrète (le dock qui remonte).</summary>
    public static readonly MotionStep Enter = new(260, Curve.Out);
    /// <summary>Sortie : toujours plus courte que l'entrée en ressort, et sans rebond.</summary>
    public static readonly MotionStep Exit = new(260, Curve.In);
    /// <summary>Tout l'écran se déplace (changement de bureau) : démarre doucement, accélère, ralentit avant de se poser.</summary>
    public static readonly MotionStep Slide = new(760, Curve.InOut);

    // --- Fenêtres des autres applis (Services/WindowAnimations.cs) ---
    /// <summary>Une fenêtre s'ouvre : elle grandit avec un tout petit rebond.</summary>
    public static readonly MotionStep WindowOpen = new(420, Curve.Spring, 9, 12);
    /// <summary>Une fenêtre se ferme : plus court que l'ouverture, sans rebond.</summary>
    public static readonly MotionStep WindowClose = new(200, Curve.In);
    /// <summary>Une fenêtre se réduit vers son icône.</summary>
    public static readonly MotionStep WindowMinimize = new(380, Curve.InOut);
    /// <summary>Une fenêtre ressort de son icône.</summary>
    public static readonly MotionStep WindowRestore = new(360, Curve.Out);
    /// <summary>Une fenêtre glisse vers sa nouvelle place (rangement, agrandir).</summary>
    public static readonly MotionStep WindowPlace = new(300, Curve.Out);
    /// <summary>Effet génie (plus long : la fenêtre s'aspire puis glisse dans l'icône).</summary>
    public static readonly MotionStep WindowGenie = new(560, Curve.InOut);
    /// <summary>Bascule en fermant.</summary>
    public static readonly MotionStep WindowTilt = new(340, Curve.InOut);

    // --- Fondus ---
    public static readonly MotionStep FadeFast = new(130, Curve.Linear);
    public static readonly MotionStep Fade = new(200, Curve.Linear);
    public static readonly MotionStep FadeSlow = new(340, Curve.Linear);

    /// <summary>Durée la plus longue en animations réduites.</summary>
    private const double ReducedMs = 160;

    // ------------------------------------------------------------ caractères

    public static IReadOnlyList<MotionCharacter> Characters { get; } = new MotionCharacter[]
    {
        new("bouncy", "Souples", 1, 1, 1),
        new("soft", "Doux et lents", 1.35, 1, 0.85),
        new("sharp", "Vifs", 0.7, 1.25, 1),
        new("stepped", "Secs", 0.5, 1, 1, Steps: 5),
    };

    public static MotionCharacter CharacterOf(string? id) => Characters.FirstOrDefault(c => c.Id == id) ?? Characters[0];
    private static MotionCharacter Now => CharacterOf(Theme.Current.Motion);

    // ------------------------------------------------------------ calcul (pur : sans fenêtre)

    /// <summary>La durée réelle d'un mouvement, en millisecondes : ambiance, puis réglage « Animations ».</summary>
    public static double Milliseconds(double ms, MotionCharacter c, string animations) => animations switch
    {
        "none" => 1,
        "reduced" => Math.Min(ms * c.Speed, ReducedMs),
        _ => ms * c.Speed,
    };

    /// <summary>
    /// L'avancement du mouvement (0 = départ, 1 = arrivée ; un ressort dépasse un peu 1 avant de se poser)
    /// à la fraction <paramref name="t"/> de sa durée.
    /// </summary>
    public static double Progress(MotionStep s, double t, MotionCharacter c, string animations)
    {
        if (animations == "none" || t >= 1) return 1;
        if (t <= 0) return 0;
        if (s.Curve == Curve.Linear) return t;
        if (animations == "reduced") return s.Curve == Curve.In ? t * t * t : Out(t); // ni rebond ni saccade
        if (c.Steps > 0) return Math.Floor(t * c.Steps) / c.Steps;
        return s.Curve switch
        {
            Curve.Spring => 1 - Math.Exp(-s.Damping * c.Damping * t) * Math.Cos(s.Frequency * c.Frequency * t),
            Curve.In => t * t * t,
            Curve.InOut => t < 0.5 ? 4 * t * t * t : 1 - Math.Pow(2 - 2 * t, 3) / 2,
            _ => Out(t),
        };
    }

    private static double Out(double t) => 1 - Math.Pow(1 - t, 3);

    public static double Progress(MotionStep s, double t) => Progress(s, t, Now, Theme.Animations);

    // ------------------------------------------------------------ utilisation

    public static TimeSpan Time(MotionStep s) => Time(s.Ms);
    /// <summary>Une durée ou un décalage, au rythme de l'ambiance et du réglage « Animations ».</summary>
    public static TimeSpan Time(double ms) => TimeSpan.FromMilliseconds(ms <= 0 ? 0 : Milliseconds(ms, Now, Theme.Animations));

    /// <summary>L'animation elle-même, pour ceux qui veulent la régler davantage (sinon <see cref="Run"/>).</summary>
    public static DoubleAnimation To(MotionStep s, double to, double? from = null, double delay = 0) => new()
    {
        From = from, To = to, Duration = Time(s), BeginTime = Time(delay),
        EasingFunction = s.Curve == Curve.Linear ? null : new MotionEase { Step = s },
    };

    /// <summary>Lance un mouvement sur une propriété ; <paramref name="then"/> est appelé à la fin.</summary>
    public static void Run(IAnimatable target, DependencyProperty property, MotionStep s, double to, double? from = null, double delay = 0, Action? then = null)
    {
        var a = To(s, to, from, delay);
        if (then != null) a.Completed += (_, _) => then();
        target.BeginAnimation(property, a);
    }

    /// <summary>Agrandit ou rétrécit (largeur et hauteur ensemble).</summary>
    public static void Scale(System.Windows.Media.ScaleTransform target, MotionStep s, double to, double? from = null)
    {
        Run(target, System.Windows.Media.ScaleTransform.ScaleXProperty, s, to, from);
        Run(target, System.Windows.Media.ScaleTransform.ScaleYProperty, s, to, from);
    }

    /// <summary>Les verres flottants suivent le mouvement image par image, le temps qu'il dure.</summary>
    public static void Follow(MotionStep s, double delay = 0) => Glass.Follow((int)(Time(s) + Time(delay)).TotalMilliseconds + 60);
}

/// <summary>La courbe d'un <see cref="MotionStep"/> pour les animations WPF.</summary>
public sealed class MotionEase : EasingFunctionBase
{
    public static readonly DependencyProperty StepProperty = DependencyProperty.Register(nameof(Step), typeof(MotionStep), typeof(MotionEase), new PropertyMetadata(Motion.Settle));
    public MotionStep Step { get => (MotionStep)GetValue(StepProperty); set => SetValue(StepProperty, value); }

    public MotionEase() => EasingMode = EasingMode.EaseIn; // la courbe est utilisée telle quelle
    protected override double EaseInCore(double t) => Motion.Progress(Step, t);
    protected override Freezable CreateInstanceCore() => new MotionEase();
}
