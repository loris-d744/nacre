namespace Nacre.Services;

/// <summary>Quelle fenêtre montrer au lancement : l'accueil (première fois), les nouveautés (après une mise à jour) ou rien.</summary>
public static class Welcome
{
    public enum Kind { None, Tour, News }

    /// <summary>La dernière version qui a quelque chose à présenter : à monter seulement quand la fenêtre « Nouveautés » change.</summary>
    public const string News = "1.5";

    /// <param name="seen"><see cref="Settings.Seen"/>.</param>
    public static Kind What(string? seen) => seen switch
    {
        "" => Kind.Tour,
        null => Kind.News,
        _ => Updater.IsNewer(News, seen) ? Kind.News : Kind.None,
    };
}
