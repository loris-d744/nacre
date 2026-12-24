using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nacre.Services;

public sealed class ManualGame
{
    public string Id { get; set; } = "manual:" + Guid.NewGuid().ToString("N")[..12];
    public string Name { get; set; } = "";
    public string Exe { get; set; } = "";
    public string? Arguments { get; set; }
    public string? Folder { get; set; }
    /// <summary>"nonofficiel" ou "autre".</summary>
    public string Category { get; set; } = "nonofficiel";
}

/// <summary>Un widget posé sur le bureau.</summary>
public sealed class WidgetConfig
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    /// <summary>music, weather, calendar, system, games, note.</summary>
    public string Type { get; set; } = "";
    /// <summary>Mise en page du contenu (s, m, l ou t = haut et étroit), déduite de la taille du widget.</summary>
    public string Size { get; set; } = "m";
    public double X { get; set; }
    public double Y { get; set; }
    /// <summary>Taille de l'écran (zone des widgets) où X et Y ont été choisis, ex. « 3392x1344 ».</summary>
    public string? Screen { get; set; }
    /// <summary>Place du widget pour chaque taille d'écran déjà vue : revenir sur un écran retrouve sa disposition.</summary>
    public Dictionary<string, double[]> Places { get; set; } = new();
    /// <summary>Agrandissement choisi en tirant le coin du widget (1 = taille normale).</summary>
    public double Scale { get; set; } = 1;
    /// <summary>Largeur et hauteur choisies en tirant les bords du widget (0 = pas encore choisies).</summary>
    public double W { get; set; }
    public double H { get; set; }
    /// <summary>Réglages propres au widget (ville de la météo, texte de la note…).</summary>
    public Dictionary<string, string> Data { get; set; } = new();
}

/// <summary>Une notification de Nacre.</summary>
public sealed class NotificationRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N")[..10];
    public string App { get; set; } = "Nacre";
    public string Title { get; set; } = "";
    public string Body { get; set; } = "";
    public DateTime Time { get; set; } = DateTime.Now;
    /// <summary>Glyphe (police d'icônes) affiché à côté.</summary>
    public string Glyph { get; set; } = "";
}

public sealed class UsageInfo
{
    public int Count { get; set; }
    public DateTime Last { get; set; }
}

/// <summary>Réglages de l'utilisateur, enregistrés dans %APPDATA%\Nacre\settings.json (jamais dans le repo).</summary>
public sealed class Settings
{
    public string? SteamApiKey { get; set; }
    public string? SteamId64 { get; set; }

    /// <summary>Image de fond du bureau ; null = fond d'écran Windows.</summary>
    public string? WallpaperPath { get; set; }

    /// <summary>« Chercher en ligne » : seulement les images faites pour l'écran, avec les mangas, et MyMemory pour les mots inconnus.</summary>
    public bool WallpaperFit { get; set; } = true;
    public bool WallpaperManga { get; set; }
    public bool WallpaperTranslate { get; set; } = true;

    public bool StartWithWindows { get; set; }

    /// <summary>Installe tout seul la dernière version publiée sur GitHub.</summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>Ce que la personne a déjà vu (voir <see cref="Welcome"/>) : null = vient d'une version sans accueil, vide = accueil
    /// à montrer, sinon la version des dernières nouveautés montrées.</summary>
    public string? Seen { get; set; }

    /// <summary>Langue de l'interface : « auto » (celle de Windows), « fr », « en », « zh » ou « ru ».</summary>
    public string Language { get; set; } = "auto";

    public HashSet<string> Hidden { get; set; } = new();
    /// <summary>Applis que l'utilisateur a classées comme jeux.</summary>
    public HashSet<string> ForcedGames { get; set; } = new();
    /// <summary>Jeux que l'utilisateur a renvoyés dans les applis (détection erronée).</summary>
    public HashSet<string> ForcedApps { get; set; } = new();

    public Dictionary<string, UsageInfo> Usage { get; set; } = new();

    /// <summary>Applis ajoutées à « Mes applis » par l'utilisateur, et celles qu'il en a retirées.</summary>
    public HashSet<string> HomeApps { get; set; } = new();
    public HashSet<string> HomeRemoved { get; set; } = new();

    /// <summary>Applis du dock (identifiants), dans l'ordre. null = pas encore choisies.</summary>
    public List<string>? DockApps { get; set; }
    /// <summary>Disposition de la barre (mode Barre). null = disposition par défaut.</summary>
    public List<BarItem>? BarItems { get; set; }
    /// <summary>Styles enregistrés par l'utilisateur (page « Styles » de « Personnaliser »).</summary>
    public List<NacreStyle> SavedStyles { get; set; } = new();
    /// <summary>Le dock a été modifié par l'utilisateur (sinon il suit la liste par défaut).</summary>
    public bool DockEdited { get; set; }
    /// <summary>Les widgets de départ (son, réseau, icônes cachées) ont déjà été posés une fois.</summary>
    public bool WidgetsSeeded { get; set; }
    /// <summary>Les widgets Son et Icônes cachées sont passés dans le petit dock (retirés une fois du bureau).</summary>
    public bool CornerDocks { get; set; }

    public List<WidgetConfig> Widgets { get; set; } = new();

    /// <summary>Onglet « Personnaliser ».</summary>
    public ThemeSettings Theme { get; set; } = new();
    /// <summary>L'explorateur de fichiers : favoris, présentation de chaque dossier… (jamais dans un style exporté).</summary>
    public FilesSettings Files { get; set; } = new();
    /// <summary>Luminosité selon l'heure (sur ce PC seulement : jamais dans un style exporté).</summary>
    public LightSettings Light { get; set; } = new();
    /// <summary>Options avancées choisies (identifiants, voir <see cref="Advanced"/>). Vide par défaut : toutes éteintes.</summary>
    public HashSet<string> AdvancedOn { get; set; } = new();

    /// <summary>Jeux ajoutés à la main (dossier + exe).</summary>
    public List<ManualGame> ManualGames { get; set; } = new();
    /// <summary>Noms et covers choisis par l'utilisateur, par identifiant de jeu.</summary>
    public Dictionary<string, string> CustomNames { get; set; } = new();
    public Dictionary<string, string> CustomCovers { get; set; } = new();

    public string DesktopTab { get; set; } = "apps";
    public string AppSort { get; set; } = "name";
    public string GameSort { get; set; } = "recent";
    public string GameFilter { get; set; } = "all";
    public string MenuFilter { get; set; } = "all";
    public string MenuSort { get; set; } = "recent";

    // --- Dynamic Island ---
    /// <summary>Raccourcis d'applis posés dans la Dynamic Island (identifiants), dans l'ordre.</summary>
    public List<string> IslandApps { get; set; } = new();
    /// <summary>Fichiers déposés dans l'étagère de la Dynamic Island (chemins : les fichiers ne sont pas copiés).</summary>
    public List<string> IslandShelf { get; set; } = new();

    /// <summary>Notifications de Nacre (nouveau jeu installé, minuteur terminé…) gardées entre deux lancements.</summary>
    public List<NotificationRecord> Notifications { get; set; } = new();

    /// <summary>État d'origine de la barre des tâches Windows, pour la remettre comme avant.</summary>
    public int? SavedTaskbarState { get; set; }

    // ------------------------------------------------------------------

    /// <summary>Copie de développement : NACRE_TEST_DOSSIER choisit un autre dossier de réglages, pour des essais sans toucher aux vrais.</summary>
    private static readonly string? TestFolder = App.IsDevCopy && Environment.GetEnvironmentVariable("NACRE_TEST_DOSSIER") is { Length: > 0 } f ? f : null;

    public static string Folder { get; } = TestFolder ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Nacre");

    public static string CacheFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Nacre", "cache");

    internal static string FilePath => Path.Combine(Folder, "settings.json");
    /// <summary>La dernière version lue sans erreur : reprise si settings.json est abîmé (coupure de courant…).</summary>
    private static string BackupOf(string path) => Path.ChangeExtension(path, ".secours.json");
    /// <summary>Le fichier abîmé, mis de côté avant d'être remplacé.</summary>
    private static string DamagedOf(string path) => Path.ChangeExtension(path, ".abime.json");

    /// <summary>
    /// Nacre s'appelait MonBureau : à la première ouverture, ses réglages (thème, widgets, dock, clé Steam…)
    /// sont recopiés tels quels de %APPDATA%\MonBureau. L'ancien dossier n'est pas touché.
    /// </summary>
    public static void TakeOverOldSettings()
    {
        try
        {
            string old = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "MonBureau");
            if (TestFolder != null || File.Exists(FilePath) || !File.Exists(Path.Combine(old, "settings.json"))) return;
            Directory.CreateDirectory(Folder);
            foreach (var f in Directory.GetFiles(old))
                File.Copy(f, Path.Combine(Folder, Path.GetFileName(f)), overwrite: false);
        }
        catch { /* au pire on repart des réglages par défaut */ }
    }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static Settings Load() => LoadFrom(FilePath);

    /// <summary>Lit les réglages ; un fichier abîmé est mis de côté et la dernière bonne copie reprise.</summary>
    internal static Settings LoadFrom(string path)
    {
        if (!File.Exists(path)) return new Settings();
        if (Read(path) is { } s)
        {
            try { File.Copy(path, BackupOf(path), true); } catch { /* la copie n'est qu'une sécurité */ }
            return s;
        }
        try { File.Copy(path, DamagedOf(path), true); } catch { }
        return Read(BackupOf(path)) ?? new Settings();
    }

    /// <summary>null si le fichier n'existe pas ou n'est pas lisible.</summary>
    private static Settings? Read(string path)
    {
        try
        {
            if (File.Exists(path) && ReadText(path) is { } text)
            {
                if (JsonSerializer.Deserialize<Settings>(text, Options) is not { } s) return null;
                s.Theme ??= new();
                s.Theme.Upgrade();
                s.Files ??= new();
                s.Widgets ??= new();
                s.Notifications ??= new();
                // Notifications gardées du temps où l'appli s'appelait MonBureau
                foreach (var n in s.Notifications) if (n.App == "MonBureau") n.App = "Nacre";
                s.AdvancedOn ??= new();
                // Styles perso abîmés (entrée ou thème absents) : retirés ; les autres sont remis en état
                s.BarItems = s.BarItems?.Where(i => i != null).ToList();
                s.SavedStyles = (s.SavedStyles ?? new()).Where(x => x?.Theme != null).ToList();
                foreach (var st in s.SavedStyles)
                {
                    st.Name = Styles.CleanName(st.Name);
                    st.Theme = Styles.Bound(st.Theme);
                    st.BarItems = st.BarItems?.Where(i => i != null).ToList();
                }
                return s;
            }
        }
        catch { /* fichier abîmé */ }
        return null;
    }

    /// <summary>Un antivirus ou une sauvegarde peut tenir le fichier un instant : on réessaie avant de le croire perdu.</summary>
    private static string? ReadText(string path)
    {
        for (int i = 0; ; i++)
            try { return File.ReadAllText(path); }
            catch (IOException) when (i < 10) { Thread.Sleep(50); }
    }

    private readonly object _lock = new();

    /// <summary>
    /// Juste avant chaque enregistrement : ceux qui gardent des réglages hors de cet objet les y recopient
    /// (les mini-widgets de la barre rangent leurs données dans <see cref="BarItems"/>).
    /// </summary>
    public static event Action<Settings>? Saving;

    public void Save()
    {
        try { Saving?.Invoke(this); } catch { /* jamais bloquant */ }
        lock (_lock)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(this, Options));
                File.Move(tmp, FilePath, true);
            }
            catch { /* on ne bloque jamais le bureau pour une sauvegarde */ }
        }
    }

    public void RecordLaunch(string id)
    {
        if (!Usage.TryGetValue(id, out var u)) Usage[id] = u = new UsageInfo();
        u.Count++;
        u.Last = DateTime.Now;
        Save();
    }
}

/// <summary>Réglages de l'onglet « Personnaliser » : couleur du thème, verre liquide, dock.</summary>
public sealed class ThemeSettings
{
    /// <summary>Couleur du thème en « #RRGGBB », ou « windows » pour suivre la couleur d'accent de Windows.</summary>
    public string Accent { get; set; } = "#5B7CFA";
    /// <summary>Fond des docks, volets et widgets : « glass » (verre liquide), « solid » (uni) ou « shaded » (légèrement ombré).</summary>
    public string Surface { get; set; } = "glass";
    /// <summary>Thème clair : surfaces claires et textes noirs (sinon surfaces sombres et textes blancs).</summary>
    public bool Light { get; set; }
    /// <summary>Flou du verre (0 à 60).</summary>
    public double Blur { get; set; } = 38;
    /// <summary>Transparence du verre (0 = très dépoli, 1 = clair).</summary>
    public double Clarity { get; set; } = 0.67;
    /// <summary>Teinte sombre posée sur le verre (0 à 0,6).</summary>
    public double Darkness { get; set; }
    /// <summary>Part de la couleur du thème dans le verre (0 à 1).</summary>
    public double ColorTint { get; set; }
    /// <summary>Force des reflets et du liseré lumineux (0 à 1).</summary>
    public double Rim { get; set; } = 1;
    /// <summary>Arrondi des coins (0,1 à 1,4 ; 1 = normal).</summary>
    public double Roundness { get; set; } = 1;
    /// <summary>Liseré des verres dans la couleur du thème (sinon lumineux, blanc).</summary>
    public bool RimAccent { get; set; }
    /// <summary>Taille des icônes du dock, en pixels.</summary>
    public double DockIcon { get; set; } = 58;
    /// <summary>Grossissement des icônes du dock au survol (1 = aucun).</summary>
    public double Magnify { get; set; } = 1.18;
    /// <summary>Le dock se cache et sort quand la souris touche le bas de l'écran (comme sur Mac).</summary>
    public bool AutoHideDock { get; set; } = true;
    /// <summary>Où poser la souris pour faire sortir le dock : « dock » (tout en bas, juste sous lui) ou « edge » (n'importe où en bas).</summary>
    public string DockReveal { get; set; } = "dock";
    /// <summary>Les petits docks se rangent quand une fenêtre passe dessous et sortent quand la souris touche le bas de l'écran sous eux.</summary>
    public bool AutoHideCorners { get; set; } = true;
    /// <summary>Aperçu des fenêtres ouvertes au survol d'une icône du dock.</summary>
    public bool DockPreviews { get; set; } = true;

    // --- Fenêtres (Alt+Tab, vue d'ensemble) ---
    /// <summary>Alt+Tab ouvre le carrousel de Nacre ; coupé, c'est celui de Windows.</summary>
    public bool AltTab { get; set; } = true;
    /// <summary>Windows+Tab ouvre la vue d'ensemble de Nacre ; coupée, c'est la vue des tâches de Windows.</summary>
    public bool Overview { get; set; } = true;
    /// <summary>Bouton de la vue d'ensemble dans le dock (dans la barre, il se place avec l'éditeur).</summary>
    public bool OverviewButton { get; set; } = true;
    /// <summary>Bureaux virtuels par Nacre (glissement, indicateur, raccourcis) ; coupés, c'est Windows.</summary>
    public bool Desktops { get; set; } = true;
    /// <summary>Indicateur des bureaux dans le dock (dans la barre, il se place avec l'éditeur).</summary>
    public bool DesktopsButton { get; set; } = true;
    /// <summary>Zones de Nacre en glissant une fenêtre avec Maj enfoncée (sans Maj, l'accrochage de Windows reste).</summary>
    public bool Snap { get; set; } = true;
    /// <summary>Modèle de zones : « auto » (tiers sur écran très large, moitiés sinon) ou un id de <see cref="Services.SnapZones.Layouts"/>.</summary>
    public string SnapLayout { get; set; } = "auto";
    /// <summary>Windows + flèches rangent la fenêtre dans les places de Nacre ; coupé, c'est Windows.</summary>
    public bool SnapKeys { get; set; } = true;
    /// <summary>Contour de la fenêtre active à la couleur de l'ambiance.</summary>
    public bool WindowBorder { get; set; } = true;
    /// <summary>Coins des fenêtres selon l'arrondi de l'ambiance (droits, petits ou ronds).</summary>
    public bool WindowCorners { get; set; } = true;
    /// <summary>Animations des fenêtres par Nacre (ouverture, fermeture, réduction, rangement) ; coupées, ce sont celles de Windows.</summary>
    public bool WindowAnimations { get; set; } = true;
    /// <summary>Ouverture et fermeture : « auto » (selon l'ambiance) ou un id de <see cref="Services.WindowFxMath.OpenStyles"/>.</summary>
    public string WindowOpenStyle { get; set; } = "auto";
    /// <summary>Réduction vers le dock : un id de <see cref="Services.WindowFxMath.MinimizeStyles"/>.</summary>
    public string WindowMinimizeStyle { get; set; } = "fly";
    /// <summary>Une fenêtre rangée ou agrandie glisse jusqu'à sa place.</summary>
    public bool WindowPlaceAnimation { get; set; } = true;

    // --- Outils du quotidien (tâche 6) ---
    /// <summary>Touches de volume : Nacre change le volume et montre son indicateur dans l'île (à la place de celui de Windows).</summary>
    public bool VolumeOsd { get; set; } = true;
    /// <summary>Ctrl + Windows + ↑ / ↓ règlent la luminosité de l'écran, avec l'indicateur.</summary>
    public bool BrightnessKeys { get; set; } = true;
    /// <summary>Impr écran et Windows + Maj + S ouvrent l'outil de capture de Nacre.</summary>
    public bool CaptureTool { get; set; } = true;
    /// <summary>Windows + V ouvre l'historique du presse-papiers de Nacre.</summary>
    public bool ClipboardHistory { get; set; } = true;
    /// <summary>L'explorateur de fichiers de Nacre (Windows + E, dock, dossiers ouverts par Nacre) à la place de celui de Windows.</summary>
    public bool FileExplorer { get; set; } = true;
    /// <summary>Les menus clic droit complets de Nacre (bureau et explorateur) ; éteint : menu court sur le bureau, menu de Windows sur les fichiers.</summary>
    public bool Menus { get; set; } = true;

    // --- Dynamic Island ---
    public bool IslandEnabled { get; set; } = true;
    public bool IslandMusic { get; set; } = true;
    public bool IslandShelf { get; set; } = true;
    public bool IslandApps { get; set; } = true;
    /// <summary>Largeur de la zone tout en haut de l'écran qui fait sortir l'île, en pixels.</summary>
    public double IslandZone { get; set; } = 320;

    // --- Notifications ---
    /// <summary>Bouton cloche dans le petit dock de droite : c'est lui qui ouvre le volet des notifications.</summary>
    public bool NotifBell { get; set; } = true;
    /// <summary>Les nouvelles notifications sortent en bulles en haut à droite ; celles des applis sont reprises de Windows (plus de bulle Windows en bas).</summary>
    public bool NotifToasts { get; set; } = true;

    // --- Horloge de l'écran d'accueil ---
    /// <summary>Taille des chiffres, en pixels.</summary>
    public double ClockSize { get; set; } = 150;
    public string ClockFont { get; set; } = "Segoe UI";
    /// <summary>Thin, Light, Normal ou Bold.</summary>
    public string ClockWeight { get; set; } = "Light";
    /// <summary>« #RRGGBB », ou « accent » pour la couleur du thème.</summary>
    public string ClockColor { get; set; } = "#FFFFFF";
    /// <summary>« 24 » (14:05), « 24s » (14:05:32) ou « 12 » (2:05 PM).</summary>
    public string ClockFormat { get; set; } = "24";
    public bool ClockDate { get; set; } = true;

    // --- Style : dock façon Mac ou barre façon Windows (les réglages des deux restent gardés) ---
    private string _barMode = "dock", _barPosition = "bottom", _barShape = "docked", _barWidth = "full";
    private double _barHeight = 48, _barMargin = 8;
    /// <summary>« dock » (le dock et les petits docks) ou « bar » (une barre façon Windows).</summary>
    public string BarMode { get => _barMode == "bar" ? "bar" : "dock"; set => _barMode = value; }
    /// <summary>Barre en bas (« bottom ») ou en haut (« top ») de l'écran.</summary>
    public string BarPosition { get => _barPosition == "top" ? "top" : "bottom"; set => _barPosition = value; }
    /// <summary>Hauteur de la barre, en pixels (36 à 72). Une case de la grille = la moitié de la hauteur utile.</summary>
    public double BarHeight { get => double.IsNaN(_barHeight) ? 48 : Math.Clamp(_barHeight, 36, 72); set => _barHeight = value; }
    /// <summary>« docked » (collée au bord) ou « floating » (flottante, coins arrondis, à <see cref="BarMargin"/> du bord).</summary>
    public string BarShape { get => _barShape == "floating" ? "floating" : "docked"; set => _barShape = value; }
    /// <summary>Écart entre la barre flottante et les bords de l'écran, en pixels (0 à 40).</summary>
    public double BarMargin { get => double.IsNaN(_barMargin) ? 8 : Math.Clamp(_barMargin, 0, 40); set => _barMargin = value; }
    /// <summary>« full » (tout l'écran) ou « fit » (ajustée au contenu, centrée).</summary>
    public string BarWidth { get => _barWidth == "fit" ? "fit" : "full"; set => _barWidth = value; }
    /// <summary>Fenêtres ouvertes dans la barre : icône + nom (sinon icône seule).</summary>
    public bool BarLabels { get; set; }
    /// <summary>Les fenêtres d'une même appli partagent une seule icône dans la barre.</summary>
    public bool BarGroupWindows { get; set; } = true;
    /// <summary>La barre se cache quand une fenêtre passe dessous (comme le dock). Par défaut toujours visible, comme Windows.</summary>
    public bool BarAutoHide { get; set; }

    // --- Apparence propre de la barre (le dock, les volets et les widgets ne changent pas) ---
    private double _barOpacity = 1, _barTint, _barIcon = 28;
    private string _barBorder = "thin";
    /// <summary>Opacité du fond de la barre (0 à 1 ; 1 = comme les docks). 0 : barre invisible mais toujours cliquable.</summary>
    public double BarOpacity { get => double.IsNaN(_barOpacity) ? 1 : Math.Clamp(_barOpacity, 0, 1); set => _barOpacity = value; }
    /// <summary>Couleur du thème en plus dans la barre (0 à 1 ; 0 = comme les docks, 1 = bien colorée).</summary>
    public double BarTint { get => double.IsNaN(_barTint) ? 0 : Math.Clamp(_barTint, 0, 1); set => _barTint = value; }
    /// <summary>Liseré de la barre : « none » (aucun), « thin » (fin et lumineux, comme les docks) ou « accent » (couleur du thème).</summary>
    public string BarBorder { get => _barBorder is "none" or "accent" ? _barBorder : "thin"; set => _barBorder = value; }
    /// <summary>Taille des icônes dans la barre, en pixels (20 à 40). Ne change pas le dock.</summary>
    public double BarIcon { get => double.IsNaN(_barIcon) ? 28 : Math.Clamp(_barIcon, 20, 40); set => _barIcon = value; }

    // --- Personnalisation en plus : police de l'interface, animations, ombres ---
    private string _uiFont = "Segoe UI", _animations = "normal";
    private double _shadow = DefaultShadow;
    /// <summary>Force des ombres par défaut (celle qu'avaient les docks avant ce réglage).</summary>
    public const double DefaultShadow = 0.42;
    /// <summary>Police de tout Nacre (docks, barre, volets, paramètres). « Segoe UI » = la police habituelle de Windows 11.</summary>
    public string UiFont
    {
        get => !string.IsNullOrWhiteSpace(_uiFont) && _uiFont.Length <= 64 && !_uiFont.Any(char.IsControl) ? _uiFont.Trim() : "Segoe UI";
        set => _uiFont = value;
    }
    /// <summary>« normal » (ressorts et rebonds), « reduced » (pas de rebond, fondus courts) ou « none » (changements instantanés).</summary>
    public string Animations { get => _animations is "reduced" or "none" ? _animations : "normal"; set => _animations = value; }
    /// <summary>Force des ombres portées (0 = aucune, 1 = très marquées ; 0,42 = comme avant).</summary>
    public double Shadow { get => double.IsNaN(_shadow) ? DefaultShadow : Math.Clamp(_shadow, 0, 1); set => _shadow = value; }


    // --- Ambiance : fond dessiné par Nacre et caractère des mouvements ---
    private string _backdrop = "", _motion = "bouncy";
    /// <summary>Le fond de Nacre affiché (voir <see cref="Backdrops.Ids"/>), celui de l'ambiance ou un autre ; vide = celui de l'utilisateur.</summary>
    public string Backdrop { get => Backdrops.Ids.Contains(_backdrop) ? _backdrop : ""; set => _backdrop = value ?? ""; }
    /// <summary>Changer d'ambiance ou de style ne change pas le fond d'écran en cours, quel qu'il soit.</summary>
    public bool KeepBackdrop { get; set; }
    /// <summary>
    /// Réglage de la v1.4, seulement lu : « allumé » cachait le fond de l'ambiance derrière celui de l'utilisateur.
    /// Voir <see cref="Upgrade"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public bool? KeepWallpaper { get; set; }

    /// <summary>Reprend les réglages d'une ancienne version : le fond affiché reste le même.</summary>
    public void Upgrade()
    {
        if (KeepWallpaper == true) { KeepBackdrop = true; Backdrop = ""; }
        KeepWallpaper = null;
    }
    /// <summary>Caractère des mouvements (voir <see cref="Services.Motion.Characters"/>).</summary>
    public string Motion { get => Services.Motion.CharacterOf(_motion).Id; set => _motion = value ?? ""; }

    public ThemeSettings Copy() => (ThemeSettings)MemberwiseClone();
}
