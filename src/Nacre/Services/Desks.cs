using Nacre.Views;

namespace Nacre.Services;

/// <summary>Les petits calculs des bureaux virtuels, sans Windows (pour les tests).</summary>
public static class DeskMath
{
    /// <summary>Au-delà, l'indicateur montre « 3 / 9 » au lieu des points.</summary>
    public const int MaxDots = 7;

    /// <summary>Le bureau voisin (<paramref name="dir"/> = -1 ou +1) ; -1 s'il n'y en a pas (on est au bout).</summary>
    public static int Step(int index, int count, int dir)
    {
        int i = index + dir;
        return index >= 0 && i >= 0 && i < count ? i : -1;
    }

    /// <summary>Où vont les fenêtres d'un bureau qu'on ferme : celui de gauche, ou de droite pour le premier. -1 s'il est seul.</summary>
    public static int Fallback(int index, int count) => count < 2 || index < 0 || index >= count ? -1 : index > 0 ? index - 1 : 1;

    /// <summary>Sens du glissement : +1 vers la droite (bureau suivant), -1 vers la gauche, 0 sur place.</summary>
    public static int Direction(int from, int to) => Math.Sign(to - from);

    /// <summary>Le nom montré : celui donné dans Windows, sinon « Bureau 2 ».</summary>
    public static string Name(string? name, int index) => string.IsNullOrWhiteSpace(name) ? L.T("Bureau {0}", index + 1) : name.Trim();

    /// <summary>Largeur des points de l'indicateur (le bureau affiché est une pastille plus longue).</summary>
    public static double DotsWidth(int count) => count <= 0 ? 0 : count > MaxDots ? 46 : (count - 1) * 13 + 20;
}

/// <summary>
/// Les bureaux virtuels vus par Nacre : la liste à jour, et les actions avec le glissement de Nacre.
/// Les fonctions cachées de Windows sont dans <see cref="VirtualDesktops"/> (seul fichier à changer si Windows change).
/// <para><see cref="Enabled"/> est faux quand l'interrupteur est coupé ou que Windows n'est pas compris : Windows garde alors
/// ses raccourcis, sa vue des tâches et ses animations.</para>
/// </summary>
public static class Desks
{
    /// <summary>Les bureaux, dans l'ordre (vide si coupé).</summary>
    public static IReadOnlyList<Desk> All { get; private set; } = Array.Empty<Desk>();
    /// <summary>La place du bureau affiché (-1 si coupé).</summary>
    public static int CurrentIndex { get; private set; } = -1;
    public static Guid CurrentId => CurrentIndex >= 0 && CurrentIndex < All.Count ? All[CurrentIndex].Id : Guid.Empty;

    /// <summary>La liste ou le bureau affiché a changé. Fil de l'interface.</summary>
    public static event Action? Changed;

    public static bool Enabled => Theme.Current.Desktops && VirtualDesktops.Available;

#if DEBUG
    /// <summary>Copie de debug : <c>NACRE_TEST_BUREAUX=fichier</c> note chaque action sur les bureaux.</summary>
    private static readonly string? TraceFile = Environment.GetEnvironmentVariable("NACRE_TEST_BUREAUX");
    internal static void Trace(string what)
    {
        if (TraceFile is { Length: > 0 }) try { File.AppendAllText(TraceFile, $"{DateTime.Now:HH:mm:ss.fff} {what}\n"); } catch { }
    }
#else
    [System.Diagnostics.Conditional("DEBUG")] // le texte n'est même pas préparé dans la version normale
    internal static void Trace(string what) { }
#endif

    public static string NameOf(int index) => index >= 0 && index < All.Count ? DeskMath.Name(All[index].Name, index) : "";

    public static void Start()
    {
        VirtualDesktops.Changed += () => { _deskOf.Clear(); Refresh(); }; // une fenêtre a pu changer de bureau
        // Si les avis de Windows ne marchent pas : un changement de bureau change aussi la fenêtre au premier plan
        FullScreen.Foreground += _ => { if (!VirtualDesktops.Listening) Refresh(); };
        Theme.Changed += Refresh;
        Refresh();
    }

    /// <summary>Relit la liste (quelques appels à Windows) ; prévient seulement si quelque chose a changé.</summary>
    public static void Refresh()
    {
        if (!Enabled)
        {
            if (All.Count == 0 && CurrentIndex == -1) return;
            (All, CurrentIndex) = (Array.Empty<Desk>(), -1);
            Changed?.Invoke();
            return;
        }
        var list = VirtualDesktops.List();
        var current = VirtualDesktops.Current();
        int index = list.FindIndex(d => d.Id == current);
        if (index == CurrentIndex && list.SequenceEqual(All)) return;
        (All, CurrentIndex) = (list, index);
        Changed?.Invoke();
    }

    /// <summary>Bureau voisin (Ctrl + Windows + ← / →, molette sur l'indicateur).</summary>
    public static void Go(int dir)
    {
        Trace($"Go {dir} (activé={Enabled}, bureau {CurrentIndex + 1}/{All.Count})");
        if (!Enabled) return;
        Refresh();
        int i = DeskMath.Step(CurrentIndex, All.Count, dir);
        if (i >= 0) GoTo(i);
    }

    public static void GoTo(int index)
    {
        if (!Enabled || index < 0 || index >= All.Count || index == CurrentIndex) return;
        Show(All[index].Id, DeskMath.Direction(CurrentIndex, index));
    }

    /// <summary>Affiche un bureau : avec le glissement, ou dans la vue d'ensemble si elle est ouverte.</summary>
    private static void Show(Guid id, int dir)
    {
        Trace($"Show sens={dir} vue={OverviewWindow.IsOpen}");
        if (OverviewWindow.IsOpen) OverviewWindow.ShowDesk(id, dir);
        else DesktopSlide.Run(dir, () => VirtualDesktops.Switch(id));
        Refresh();
    }

    /// <summary>Nouveau bureau à la fin (Ctrl + Windows + D) ; <paramref name="go"/> : y aller tout de suite.</summary>
    public static Guid New(bool go)
    {
        if (!Enabled) return Guid.Empty;
        var id = VirtualDesktops.Create();
        if (id == Guid.Empty) return id;
        Refresh();
        if (go) Show(id, +1);
        return id;
    }

    /// <summary>Ferme un bureau (Ctrl + Windows + F4 pour celui affiché) ; ses fenêtres passent sur le voisin.</summary>
    public static void Close(int index)
    {
        if (!Enabled) return;
        Refresh();
        int fallback = DeskMath.Fallback(index, All.Count);
        if (fallback < 0) return; // le dernier bureau reste
        Guid id = All[index].Id, to = All[fallback].Id;
        if (index == CurrentIndex && !OverviewWindow.IsOpen) DesktopSlide.Run(DeskMath.Direction(index, fallback), () => VirtualDesktops.Remove(id, to));
        else
        {
            VirtualDesktops.Remove(id, to);
            if (index == CurrentIndex) OverviewWindow.DeskShown(DeskMath.Direction(index, fallback));
        }
        Refresh();
    }

    /// <summary>Envoie une fenêtre sur un autre bureau (elle disparaît de celui-ci).</summary>
    public static bool Move(IntPtr hwnd, Guid id)
    {
        if (!Enabled || id == Guid.Empty) return false;
        bool ok = VirtualDesktops.Move(hwnd, id);
        _deskOf.Remove(hwnd);
        Refresh();
        return ok;
    }

    /// <summary>Les fenêtres de chaque bureau (pour les vignettes de la vue d'ensemble).</summary>
    public static Dictionary<Guid, List<IntPtr>> WindowsByDesk()
    {
        var map = All.ToDictionary(d => d.Id, _ => new List<IntPtr>());
        if (!Enabled) return map;
        // On ne demande à Windows que pour les nouvelles fenêtres : il prévient quand une fenêtre change de bureau (voir Start)
        bool remember = VirtualDesktops.Listening;
        var seen = new Dictionary<IntPtr, Guid>();
        foreach (var (h, _) in WindowTracker.Enumerate(allDesktops: true))
        {
            if (!remember || !_deskOf.TryGetValue(h, out var id)) id = VirtualDesktops.DesktopOf(h);
            seen[h] = id;
            if (map.TryGetValue(id, out var l)) l.Add(h);
        }
        _deskOf = seen; // les fenêtres fermées sont oubliées
        return map;
    }

    /// <summary>Le bureau de chaque fenêtre, déjà demandé à Windows.</summary>
    private static Dictionary<IntPtr, Guid> _deskOf = new();
}
