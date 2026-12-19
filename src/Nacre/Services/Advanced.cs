namespace Nacre.Services;

/// <summary>
/// Une option avancée : elle touche à Windows ou aux autres applis, donc éteinte par défaut et coupée pendant les jeux.
/// </summary>
/// <param name="Id">Identifiant enregistré dans les réglages (ne plus le changer une fois publié).</param>
/// <param name="What">Ce que ça fait, en une phrase simple.</param>
/// <param name="Risk">Ce qui peut mal se passer, et comment revenir en arrière. Obligatoire.</param>
/// <param name="Apply">Met en marche (vrai) ou remet Windows comme avant (faux). Appelé sur le fil de l'interface.</param>
public sealed record AdvancedOption(string Id, string Name, string What, string Risk, Action<bool> Apply);

/// <summary>
/// Les options avancées. Pour en ajouter une : une ligne dans <see cref="All"/>, rien d'autre. La page des Paramètres
/// n'apparaît que s'il y en a ; le choix est enregistré ; l'option est coupée toute seule pendant un jeu ou une vidéo en
/// plein écran et quand Nacre se ferme, puis remise.
/// </summary>
public static class Advanced
{
    public static List<AdvancedOption> All { get; } = new()
    {
        // (vide pour l'instant : les tâches suivantes de docs/feuille-de-route.md y ajouteront les leurs)
    };

    private static Func<string, bool> _chosen = _ => false;
    private static Func<bool> _paused = () => FullScreen.Active;
    private static readonly HashSet<string> _running = new();

    /// <summary>L'option est en marche en ce moment (choisie, et pas coupée par un jeu).</summary>
    public static bool IsRunning(string id) => _running.Contains(id);

    /// <param name="paused">Remplace la détection de plein écran (tests).</param>
    public static void Start(Func<string, bool> chosen, Func<bool>? paused = null)
    {
        _chosen = chosen;
        if (paused != null) _paused = paused;
        else { FullScreen.Changed -= Refresh; FullScreen.Changed += Refresh; _paused = () => FullScreen.Active; }
        Refresh();
    }

    /// <summary>À appeler quand un choix change ; met en marche ou coupe seulement ce qui doit l'être.</summary>
    public static void Refresh()
    {
        bool paused = _paused();
        foreach (var o in All.ToList()) Switch(o, !paused && _chosen(o.Id));
    }

    /// <summary>Nacre se ferme : tout est remis comme avant.</summary>
    public static void Stop()
    {
        FullScreen.Changed -= Refresh;
        foreach (var o in All.ToList()) Switch(o, false);
    }

    private static void Switch(AdvancedOption o, bool on)
    {
        if (on == _running.Contains(o.Id)) return;
        if (on) _running.Add(o.Id); else _running.Remove(o.Id);
        try { o.Apply(on); }
        catch (Exception ex) { App.Log(ex); } // une option qui échoue ne gêne ni les autres ni le bureau
    }
}
