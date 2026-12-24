# Feuille de route — « un nouveau PC »

**But :** une fois Nacre lancé, on doit avoir l'impression d'avoir un nouvel ordinateur, pas seulement un nouvel
écran d'accueil. Presque toute l'interface visible de Windows passe au style Nacre.

## Choix de l'utilisateur (19/12/2026)

- **Profondeur :** par-dessus Windows, sans risque, **plus des options avancées** : désactivées par défaut, coupées
  pendant les jeux. Ne pas modifier l'intérieur des autres applis dans la partie de base.
- **Priorités :** Alt+Tab et bureaux virtuels ; fenêtres et animations ; fichiers et outils du quotidien.
- **Style :** au choix de l'utilisateur, avec plusieurs **ambiances** complètes qui changent tout l'ordinateur d'un coup.
- **Rythme :** une base commune, puis **une tâche à la fois**. L'utilisateur teste avant de passer à la suivante.

## Règles communes à toutes les tâches

1. **Une tâche = une session.** Elle commence par lire `CLAUDE.md` et ce fichier, puis le code concerné, et **pose ses
   questions sous forme de QCM** (4 au plus à la fois, avec une option recommandée) avant de coder.
2. Chaque nouveauté suit l'ambiance choisie (couleurs, formes, durées d'animation) et les réglages
   « Animations » normales, réduites ou aucune.
3. Chaque nouveauté a son **interrupteur** dans les Paramètres. Coupée, ou quand Nacre se ferme ou plante, Windows
   retrouve son comportement normal.
4. Rien ne gêne un jeu ou une vidéo en plein écran.
5. Nacre reste léger : repère de la v1.3.1 au repos, environ 0,6 s de processeur par minute et 100 Mo de mémoire vive.
   Mesurer avant et après ; préférer les évènements de Windows aux vérifications répétées.
6. Textes traduits (en, zh, ru), `--tests` toujours au vert, avec de nouveaux tests pour la logique ajoutée.
7. À la fin : essai à l'écran, commit, mise à jour de l'avancement ci-dessous. **Publier une version seulement si
   l'utilisateur le demande.**
8. **Passe d'optimisation après validation.** Une fois que l'utilisateur a essayé la tâche et dit qu'elle lui convient,
   la même session fait une passe dédiée à la légèreté de ce qu'elle a ajouté : mesurer le processeur et la mémoire
   (au repos et pendant l'usage de la nouveauté), retirer le travail inutile (minuteries, allocations, calculs répétés,
   ressources gardées sans raison), remesurer, vérifier que tout marche pareil à l'écran, `--tests` au vert, commit.
   Donner à l'utilisateur les chiffres avant/après. La tâche suivante ne commence qu'après cette passe.

## Tâches, dans l'ordre

| N° | Tâche | Contenu | État |
|---|---|---|---|
| 1 | **La base : ambiances et animations** | Ambiances complètes (elles prolongent les styles existants), animations communes, détection « jeu en cours », emplacement des options avancées dans les Paramètres | Fait (19/12/2026, publié : v1.4) |
| 2 | **Alt+Tab et vue d'ensemble** | Sélecteur de fenêtres avec aperçus en direct, vue de toutes les fenêtres ouvertes | Fait (20/12/2026, publié : v1.4) |
| 3 | **Bureaux virtuels** | Passage animé d'un bureau à l'autre, création, déplacement des fenêtres, indicateur dans le dock et la barre | Fait (21/12/2026, publié : v1.4) |
| 4 | **Rangement et habillage des fenêtres** | Zones d'accrochage, raccourcis, coins et bordures aux couleurs de l'ambiance | Fait (21/12/2026, publié : v1.4) |
| 5 | **Animations des fenêtres** | Ouverture, fermeture, réduction vers le dock ; effets poussés dans les options avancées | Fait et optimisé (21/12/2026, publié : v1.4) |
| 6 | **Volume, luminosité, capture, presse-papiers** | Indicateurs à l'écran, outil de capture, historique du presse-papiers | Fait et optimisé (22/12/2026, publié : v1.4) |
| 7 | **Explorateur de fichiers** | Fenêtre de fichiers Nacre : navigation, aperçus, onglets, opérations sûres (corbeille, annulation) | Fait et optimisé (22/12/2026, publié : v1.4) |
| 8 | **Menus clic droit** | Menus au style Nacre sur le bureau et dans l'explorateur Nacre ; ailleurs, seulement ce que Windows permet | Fait et optimisé (22/12/2026, publié : v1.4) |
| 9 | **Assemblage final** | Premier lancement « nouveau PC », cohérence de l'ensemble, légèreté, vérification de tous les interrupteurs | Fait (22/12/2026, publié : v1.4) |

**Dépendances :** la 1 passe avant toutes les autres ; la 3 réutilise la vue d'ensemble de la 2 ; la 5 vient après la 4 ;
la 8 vient après la 7 ; la 9 en dernier.

**Mis de côté pour l'instant** (non retenu dans les priorités) : écran d'accueil à l'ouverture de session, écran de veille,
menu arrêter/redémarrer plein écran. Plusieurs écrans et thème clair : voir « À venir » dans le `README.md`.

## Après la v1.4 (publié dans la v1.5, le 24/12/2026)

- **Corrigé** : éclairage nocturne invisible ; luminosité qui restait parfois bloquée jusqu'au redémarrage de Nacre.
- **Explorateur** : les zip s'ouvrent dans Nacre (lecture, copie, « Tout extraire ») ; tri par date vraiment chronologique, « Date d'ajout »,
  « Utiliser pour tous les dossiers ». On peut y glisser ou coller ce qui vient d'un zip ouvert dans Windows, ou une pièce jointe.
- **Luminosité** : molette sur la ligne des réglages rapides, luminosité selon l'heure (éteinte au départ), plusieurs écrans ensemble.
- **Fonds d'écran** (24/12/2026) : onglet « Fond d'écran », 40 photos, fond « Nacre ». Choix de l'utilisateur : images rangées dans Nacre,
  grandes photos et vrais ultra-larges mélangés, changer d'ambiance remet le fond de l'ambiance (sauf « Garder mon fond d'écran »).
  - `Theme.Backdrop` = le fond de Nacre affiché, quel qu'il soit ; vide = celui de l'utilisateur (`WallpaperPath`, sinon Windows).
    `KeepBackdrop` remplace `KeepWallpaper` de la v1.4 (`ThemeSettings.Upgrade`). Le fond ne compte pas pour reconnaître l'ambiance.
  - Première installation : fond « Nacre ». Mise à jour : rien ne change, la fenêtre « Nouveautés » le propose (`Welcome.News` = 1.5 :
    **la prochaine version doit donc être la 1.5**).
  - Une photo s'affiche à la vraie taille de l'écran (avant : 1920 de large, donc floue). `Wallpaper.Focus` : la partie gardée en 21:9 et 32:9.
  - Fond « Nacre » : calculé par un script Python et Blender (non gardés dans le dépôt) ; seul `nacre.jpg` compte.
  - **Mesures** (3440×1440) : mémoire réservée 189 → 211 Mo avec Forêt, 227 Mo avec Nacre ; mémoire vive inchangée (62 Mo) ; un fond se
    charge en 50 à 70 ms ; galerie 70 ms. Programme à télécharger : 77 → environ 150 Mo.
  - **Vérifié** : les 48 fonds de 1280×720 à 5120×1440 (calculés, pas sur de vrais écrans) ; essayer, fermer, enregistrer ; reprise de la v1.4.
    Aussi : image perso (choisir, annuler, rechoisir, fermer, enregistrer), menu du bureau > Fond d'écran, accueil du premier lancement
    (clics déclenchés par un programme d'essai extérieur branché avec `DOTNET_STARTUP_HOOKS`, sans rien ajouter à Nacre).
  - **Lisibilité** : `Glass.ReadBackdrop` relève la clarté du fond (image de 96 de large, ~1 ms) et `DarkenFor` pose un voile sombre sous les
    widgets, seulement là où le fond est clair. Contraste du texte blanc sur la Vague : 1,3 à 1,8 → 5,8 à 6,5 (il faut 4,5). Rien pour les thèmes
    clairs (texte noir) ni les verres flottants (dock, volets). Rétro : le reflet du haut reste clair (2,4 à 2,7), c'est son style.
    Bureau et aperçus des paramètres passent par le même calcul (`Glass.AutoDark`) : ne pas le recopier.
  - **Passe d'optimisation** (24/12/2026, copie de debug, 3440×1440), avant → après. Un fond n'est lu que s'il change vraiment
    (`DesktopWindow._shown`) : « Enregistrer » 62-66 → 9-11 ms, « Fond d'écran Windows » 109-141 → ~61 ms (il était lu deux fois), couleur du thème
    avec une photo 82 → 3 ms. Onglet ouvert ~308 → ~291 Mo de mémoire privée (cases lues à leur taille, et plus nettes). Repos inchangé :
    ~230 Mo, processeur au repos sans changement mesurable. Rien ne reste en mémoire : la carte graphique rend les fonds essayés en ~5 s (mesurer après ce délai).
    Essayé sans gain, ne pas refaire : remplacer `WriteableBitmap` dans `Backdrops.Cut` (un tableau .NET y ajoute même ~30 Mo).
  - **Pas vérifié** : vrai écran 32:9.
- **Chercher en ligne** (24/12/2026, onglet « Fond d'écran ») : Wallhaven, par mots-clés. Conception et règles du site à respecter :
  `docs/superpowers/specs/2026-12-24-fonds-en-ligne-design.md`.
  - `OnlineWallpapers.cs` : recherche, tri des réponses (tout public, JPEG ou PNG, 60 Mo au plus, adresses de wallhaven.cc seulement), téléchargement.
    Une image essayée va dans `%APPDATA%\Nacre\fonds\essai`, vidé à la fermeture des paramètres ; « Enregistrer » la déplace dans `fonds` (`Keep`).
  - `SearchWords.cs` + `Assets/mots.txt` : dictionnaire (`anglais|français|chinois|russe`, français sans accents). Ajouter un mot = une ligne.
    Mot inconnu : MyMemory, puis retenu dans `mots-appris.json`.
  - L'état de la recherche vit dans `SettingsWindow._online` : les onglets sont reconstruits par certains réglages.
  - **Mesures** (copie de debug, 3440×1440, mémoire privée) : au lancement 290 Mo, onglet 345, 72 résultats 357, après fermeture 265 : rien ne reste.
    Une recherche répond en ~0,3 s, une image s'affiche en 0,2 à 0,4 s (elles pesaient 0,1 à 6 Mo).
  - **Vérifié** pour de vrai : recherche, mot rare, « Voir plus », filtres (écran, manga, traduction), essayer / Fermer / Enregistrer, supprimer, sans internet, en, zh, ru.
    **Pas vérifié** : trop de recherches d'affilée (erreur 429, non provoquée exprès).
- **Thèmes** : confiés à Gemini (`AGENTS.md`, `docs/guide-themes.md`) ; un fond peut maintenant être une image.
  Première ambiance ajoutée : **Forêt** (demande de fusion n° 2). Gemini étant à court de quota, Claude a fait **Océan**, **Désert** et
  **Cosmos** (choix de l'utilisateur : vraies photos, tout d'un coup). « Espace » s'appelle Cosmos : ce mot était déjà la touche Espace dans les traductions.
- **Textes noirs** (thèmes clairs) : Paramètres > Apparence > « Couleur des textes », réglage `Light`. Toute couleur de texte, d'icône ou de
  voile discret passe par `Views/Ink.cs` (`Ink.Full`, `Ink.A(0x26)`, `Ink.Well`), ou `{DynamicResource TextMain}` / `Ink26` en XAML ; jamais
  `Brushes.White`, sauf sur la couleur du thème ou une image. Le menu de jeux reste toujours sombre.

## La base commune (tâche 1) : comment s'en servir

À utiliser dans toutes les tâches suivantes, plutôt que d'en refaire un bout à part.

**Choix de l'utilisateur (19/12/2026) :** trois ambiances, Nacre, Aurore et Rétro (Néon a été retirée
le 20/12/2026 « pour l'instant » : sa recette est dans le commit `2eac691`, son fond reste dans `Backdrops.cs` ; Rétro, d'abord un terminal vert, évoque depuis Windows XP et le style
« Frutiger Aero », à sa demande). Une ambiance change aussi le fond et
l'horloge, mais ni les sons, ni le dock ou la barre. Chacune a ses propres mouvements. Une seule page « Ambiances » : les
ambiances en haut, les dispositions (dock ou barre) en dessous.

- **Couleurs et formes** (`Services/Theme.cs`) : ne jamais écrire une couleur de panneau ou un arrondi en dur. Dans une fenêtre,
  prendre `Ui.Frame` ou les ressources `PanelBack`, `PanelEdge`, `PanelRadius`, `MenuBack`, `MenuRadius`, `ItemRadius`,
  `ChipRadius`, `ButtonRadius`, `Accent` avec `SetResourceReference` (ou `DynamicResource`). Elles changent toutes seules.
  Pour un dessin fait à la main, suivre `Theme.Changed`.
- **Ambiances** (`Services/Styles.cs`) : ce sont des `NacreStyle` avec `Scope = Look` (tout sauf la disposition) ; les
  dispositions ont `Scope = Layout` ; un style enregistré ou importé garde les deux (`All`). Un nouveau réglage de
  `ThemeSettings` est de l'apparence, sauf s'il est ajouté à `LayoutProps` (disposition) ou à `NotStyle` (choix personnel, jamais
  exporté). Les fonds sont dessinés par `Services/Backdrops.cs`, une seule fois, sans fichier image.
- **Mouvements** (`Services/Motion.cs`) : `Motion.Run(élément, propriété, pas, valeur)`, `Motion.Scale`, ou `Motion.To` / `Motion.Time`. Choisir un
  pas par son rôle, pas par sa durée : `Pop` (petit élément qui apparaît), `Grow` (panneau qui s'ouvre), `Arrive` (élément qui
  glisse à sa place), `Settle` (suivi de la souris, réarrangement), `Enter` / `Exit` (fenêtre ou volet), `FadeFast` / `Fade` /
  `FadeSlow`. Le caractère de l'ambiance et le réglage « Animations » (réduites : 160 ms au plus, sans rebond ; aucune :
  tout de suite) s'appliquent tout seuls, le réglage de l'utilisateur passe toujours devant.
- **Jeu ou vidéo en plein écran** (`Services/FullScreen.cs`) : `FullScreen.Active`, `OnPrimary`, `Window`, et l'évènement `Changed`
  (fil de l'interface). Une fenêtre seulement agrandie ne compte pas. Ne pas refaire cette détection ailleurs, ni ajouter de minuterie.
- **Options avancées** (`Services/Advanced.cs`) : ajouter un `AdvancedOption(id, nom, ce que ça fait, risque, apply)` à `Advanced.All`.
  L'onglet apparaît dès qu'il y en a une. Éteinte par défaut ; `apply(false)` doit tout remettre comme Windows l'avait : il est
  appelé quand l'option est décochée, pendant un jeu ou une vidéo en plein écran, et quand Nacre se ferme. Traduire nom, effet et risque.
- **Pour vérifier** : `Nacre.exe --ambiances <dossier>` photographie chaque ambiance en Dock et en Barre (bureau, île,
  notifications) sans rien enregistrer. Copie de debug seulement : `NACRE_TEST_PLEIN_ECRAN=<fichier>` note chaque changement de plein
  écran, `NACRE_TEST_AVANCEES=1` montre la page des options avancées avec une option d'essai.

## Alt+Tab et vue d'ensemble (tâche 2) : comment s'en servir

**Choix de l'utilisateur (20/12/2026) :** un carrousel (fenêtre choisie en grand au milieu) ; une entrée par fenêtre, pas par appli ; les
fenêtres réduites à la fin, un peu estompées ; vue d'ensemble par Windows+Tab et par un bouton dans le dock et la barre (pas de coin
d'écran) ; recherche en tapant directement ; fond = l'écran flouté ; les deux allumés par défaut ; **Nacre aussi pendant un jeu ou
une vidéo en plein écran**, sauf en plein écran « exclusif », où rien ne peut s'afficher par-dessus : Windows garde alors Alt+Tab.

- **Pour la tâche 3 (bureaux virtuels)**, dans `Views/OverviewWindow.cs` : la bande du haut `_header` (84 px, occupée seulement par la
  recherche) leur est réservée ; `ListWindows` choisit les fenêtres montrées (y mettre celles du bureau regardé) ; `Sync` compare avec
  ce qui est affiché et fait glisser les aperçus d'une liste à l'autre.
- **Aperçus en direct** (`Views/LiveTile.cs`) : une petite fenêtre par aperçu, dessinée par Windows. Toujours les libérer (`Dispose`) dès que
  rien n'est affiché. La souris les traverse, vers la fenêtre de Nacre dessous.
- **Ordre et premier plan** (`Services/WindowOrder.cs`) : `Current()` donne les fenêtres de la plus récente à la plus ancienne, `Activate(fenêtre)`
  passe une fenêtre devant malgré les limites de Windows. Ne pas refaire ça ailleurs.
- **Clavier** (`Services/KeyHook.cs`, règles dans `KeyLogic.cs`) : un seul crochet pour tout Nacre, sur son propre fil. Un nouveau raccourci
  s'ajoute dans `KeyLogic`, avec son test. Alt, Maj, Ctrl et Windows ne sont jamais retenus, donc jamais « coincés ».
- **Places** (`Services/WindowLayout.cs`) : calcul pur du carrousel et de la grille, testé de 1280×720 à 3440×1440 et jusqu'à 60 fenêtres.
- **Une barre déjà personnalisée** ne reçoit pas le bouton toute seule : il s'ajoute avec « Modifier la disposition… ».
- **Mesuré** au repos : 0,5 à 0,6 s de processeur par minute, comme avant.
- **Pas vérifié** : jeu en plein écran exclusif, vrai clavier ; fenêtre administrateur corrigée le 21/12/2026 (l'Alt+Tab de Windows prend le relais), à revérifier par l'utilisateur (essais faits avec des
  touches simulées).

## Bureaux virtuels (tâche 3) : comment s'en servir

**Choix de l'utilisateur (21/12/2026) :** indicateur en petits points (la pastille de couleur = le bureau affiché) ; passage par
**glissement** (l'écran glisse comme une page) ; les raccourcis de Windows gardés (Ctrl+Win+←/→, Ctrl+Win+D, Ctrl+Win+F4) ; dans la
vue d'ensemble, une bande de vignettes en haut, « + » pour un nouveau bureau, et on **glisse** une fenêtre sur un bureau pour l'y
envoyer (ou clic droit « Déplacer vers »). Pas de fond d'écran différent par bureau (non demandé). Allumé par défaut.

- **Fonctions cachées de Windows** (`Services/VirtualDesktops.cs`) : le **seul** fichier qui parle à `IVirtualDesktopManagerInternal`,
  `IVirtualDesktop`, `IApplicationViewCollection` et aux avis de Windows. Forme de Windows 11 24H2 et suivants (26100, Insider 26300).
  Au premier usage, il vérifie que les réponses ont du sens ; sinon `Available` est faux et **Windows garde tout** (bureaux, raccourcis,
  vue des tâches). Si l'Explorateur redémarre, il se reconnecte une fois. Seule `DesktopOf` passe par la fonction officielle. Quand une
  nouvelle version de Windows change les numéros (GUID) ou l'ordre des fonctions, c'est ce fichier seul qu'il faut adapter
  (repère : le projet libre « VirtualDesktop » de MScholtes suit ces changements).
- **Vue de Nacre** (`Services/Desks.cs`) : `Desks.All`, `CurrentIndex`, l'évènement `Changed` (fil de l'interface), et les actions
  `Go(±1)`, `GoTo(i)`, `New(go)`, `Close(i)`, `Move(fenêtre, bureau)`, `WindowsByDesk()`. `Desks.Enabled` = interrupteur allumé **et**
  Windows compris. Les calculs purs (voisin, bureau de repli, nom « Bureau 2 », largeur des points) sont dans `DeskMath`, testés.
- **Glissement** (`Views/DesktopSlide.cs`) : photo de l'écran, image posée par-dessus, changement de bureau dessous, photo du nouveau
  bureau **à travers** l'image (elle est exclue des captures avec `SetWindowDisplayAffinity`), puis les deux pages glissent.
  Chaque page est une fenêtre dessinée une seule fois que Windows déplace, depuis un fil à part calé sur l'écran (`DwmFlush` puis
  `SetWindowPos` asynchrone, la nouvelle page d'abord) : redessiner tout l'écran dans WPF à chaque image laissait des trous de
  20 à 40 ms (mesuré à 3440×1440, 165 Hz) ; maintenant 126 images en 0,76 s, aucun trou. `DeferWindowPos` refuse les fenêtres
  d'un autre fil (erreur 1405). Plusieurs écrans : repli dans une seule fenêtre (les pages déborderaient sur l'écran voisin)
  (`Motion.Slide`, 0,76 s : départ et arrivée en douceur, sans rebond ; un ressort faisait presque tout le trajet en 0,1 s et ne se voyait pas). Le dock, la barre et les autres fenêtres de Nacre (présentes sur tous les bureaux car « fenêtres outils ») restent
  immobiles au-dessus. Animations « aucune » : changement immédiat.
- **Fenêtres de Nacre** : une fenêtre `WS_EX_TOOLWINDOW` est visible sur tous les bureaux. Une nouvelle fenêtre de Nacre qui doit rester
  à l'écran en changeant de bureau doit l'être aussi.
- **Fenêtres listées** : `WindowTracker.Enumerate()` ne donne que le bureau affiché (Windows « cache » les autres) ;
  `Enumerate(allDesktops: true)` donne aussi celles des autres bureaux.
- **Indicateur** : élément `BarTypes.Desktops` de `BarElements` (dans le dock à côté du bouton de la vue d'ensemble, dans la barre par
  l'éditeur ; une barre déjà personnalisée ne le reçoit pas toute seule). Clic sur un point : y aller ; molette : voisin ; clic droit :
  nouveau, fermer, vue d'ensemble. Plus de 7 bureaux : « 3 / 9 ».
- **Réglages** : `Desktops` et `DesktopsButton` (onglet « Fenêtres »), dans `Styles.NotStyle`.
- **Pour vérifier** : `Nacre.exe --diagnostic` liste les bureaux (sans titres de fenêtres). Copie de debug : `NACRE_TEST_BUREAUX=<fichier>`
  note chaque action (touche, glissement, photos) ; avec `NACRE_TEST_TOUCHES=1`, les raccourcis simulés marchent.
- **Mesuré** au repos (copie de debug, 3 bureaux) : 0,67 s de processeur par minute, 96 Mo.
- **Passe d'optimisation** (21/12/2026, version normale, 2 bureaux, 3440×1440 à 165 Hz) : au repos, rien de mesurable
  (0,67 s/min avec les bureaux, 0,84 sans : le bruit d'une mesure à l'autre va de 0,67 à 0,91) et 3 Mo. Avant → après :
  10 changements de bureau 0,38 → 0,52 s de processeur (bruit ; surtout les deux photos de l'écran), mémoire privée ~310 Mo
  sans hausse ; vue d'ensemble ouverte 0,08 → 0,09 s en 15 s. Retiré : relecture des bureaux à chaque fenêtre mise au premier
  plan quand Windows prévient déjà (`VirtualDesktops.Listening`), question « quel bureau ? » posée à Windows pour chaque fenêtre
  toutes les 1,2 s dans la vue d'ensemble (`Desks._deskOf`, vidé par les avis de Windows), déplacements de page au même pixel,
  textes de `Desks.Trace` préparés dans la version normale (`[Conditional("DEBUG")]`).
- **Vérifié à l'écran** (3440×1440, Insider 26300) : Ctrl+Win+D/←/→/F4, glissement, clic sur un point de la barre, vue d'ensemble
  (vignettes, clic, glisser une fenêtre, fermer un bureau), points dans les 3 ambiances en Dock et en Barre.
- **Pas vérifié** : autres versions de Windows (repli prévu, non essayé), petits écrans, vrai clavier (touches simulées), molette et
  menu clic droit de l'indicateur, menu « Déplacer vers » (seul le glisser a été essayé), fenêtre administrateur.
- **Limite connue** : Windows affiche sa petite étiquette « Bureau 2 » en bas de l'écran à chaque changement ; elle vient de Windows.

## Rangement et habillage des fenêtres (tâche 4) : comment s'en servir

**Choix de l'utilisateur (21/12/2026) :** zones de Nacre en glissant une fenêtre **avec Maj** (sans Maj, l'accrochage de Windows
reste) ; une option avancée « Remplacer l'accrochage de Windows » les montre sans Maj et coupe celui de Windows ; zones en
**modèles au choix** (moitiés, tiers, quarts, un grand + deux petits, centre large, six cases ; « automatique » = tiers sur un écran
très large, moitiés sinon) ; **Windows + flèches repris par Nacre** ; habillage : **contour de la fenêtre active** à la couleur de
l'ambiance, **coins selon l'ambiance**, et **barres de titre teintées** en option avancée. Tout allumé par défaut, sauf les options avancées.

- **Calculs purs** (`Services/SnapZones.cs`, testés) : `Layouts`, `Resolve(id, largeur, hauteur)`, `Place` (zones en pixels, bords
  arrondis pareil pour deux voisines : ni trou ni chevauchement), `Hit` (zone sous la souris ; près du bord commun de deux zones qui
  partagent tout un côté, elles fusionnent), `Target`, et pour le clavier `SnapSpot`, `Next` (moitié → tiers → deux tiers ; depuis
  l'autre côté : taille d'avant), `SpotOf` (place reconnue à quelques pixels près), `Centered`.
- **Rangement** (`Services/WindowSnap.cs`) : Windows prévient du début et de la fin d'un glissement (`EVENT_SYSTEM_MOVESIZESTART/END`) ;
  la souris n'est suivie (minuterie de 15 ms) **que pendant** un glissement. Si la taille change, c'est un redimensionnement : on
  s'arrête. Au lâcher, Nacre place la fenêtre juste après Windows (pour gagner s'il l'a aussi accrochée). `Move(fenêtre, rectangle,
  avant)` compte le bord invisible des fenêtres (`DWMWA_EXTENDED_FRAME_BOUNDS`) et retient la place d'avant (`_before`, 64 au plus)
  pour Windows + ↓. `IsAppWindow` et `WorkArea` servent aussi à l'habillage : les réutiliser.
- **Calque des zones** (`Views/SnapOverlay.cs`) : fenêtre transparente que la souris traverse, posée **juste derrière** la fenêtre
  rangée (elle reste nette). Zones en verre discret (`PanelEdge`, `PanelRadius`), zone visée en `Accent` / `AccentSoft` qui glisse
  avec `Motion.Settle` ; `Flash` la montre un instant après Windows + flèches.
- **Clavier** : `KeyCommand.SnapLeft/Right/Up/Down` dans `KeyLogic` (Windows + flèche sans Ctrl, Alt ni Maj ; Maj = changer d'écran,
  laissé à Windows), touche vide comme pour les bureaux. Laissé à Windows pendant un jeu ou une vidéo en plein écran et devant une
  fenêtre administrateur (`leaveToWindows`).
- **Habillage** (`Services/WindowFrames.cs`) : seulement par Windows (DWM, `DwmSetWindowAttribute` marche sur les fenêtres des
  autres applis) : contour `DWMWA_BORDER_COLOR` sur la seule fenêtre active (remis à « comme Windows » quand elle perd la main),
  coins `DWMWA_WINDOW_CORNER_PREFERENCE` (`CornerOf` : arrondi < 0,35 droits, < 0,8 petits — Rétro —, sinon ceux de Windows, donc
  rien à faire pour Nacre et Aurore), barre de titre `DWMWA_CAPTION_COLOR` + `TEXT_COLOR` (option avancée). Une fenêtre est habillée
  quand elle passe au premier plan (`FullScreen.Foreground`), et toutes d'un coup quand l'ambiance change. Les applis qui dessinent
  leur propre barre (navigateurs, Explorateur) ne changent pas de barre de titre.
- **Remise comme avant** : `Stop()` remet chaque fenêtre touchée ; `Services/WindowSnap.cs` contient aussi `Recovery`, qui note
  dans `%APPDATA%\Nacre\a-remettre.json` ce qui est changé dans Windows (« frames », « arranging ») tant qu'il l'est ; au démarrage
  suivant d'un plantage, `RecoverAfterCrash` remet tout. Une prochaine tâche qui change un réglage de Windows doit passer par lui.
- **Accrochage de Windows** : `SPI_SETWINARRANGING` prend sa valeur dans **uiParam** (pas pvParam, contrairement à la doc), sans
  `SPIF_UPDATEINIFILE` : rien n'est enregistré, une nouvelle session remet le réglage de toute façon.
- **Réglages** : `Snap`, `SnapLayout`, `SnapKeys`, `WindowBorder`, `WindowCorners` (onglet « Fenêtres », dans `Styles.NotStyle`) ;
  options avancées `snap.replace` et `frames.caption` (déclarées dans `App.xaml.cs`). Aperçu en direct : `WindowsScene`.
- **Pour la tâche 5 (animations des fenêtres)** : la fenêtre rangée est posée d'un coup (`WindowSnap.Move`), seul le calque est
  animé ; y brancher l'animation du déplacement si elle est faite. Les évènements de glissement et `FullScreen.Foreground` existent
  déjà : ne pas ajouter d'autre surveillance. Un évènement d'ouverture ou de fermeture de fenêtre servira aussi à habiller une
  fenêtre dès son ouverture (aujourd'hui : à son premier passage au premier plan).
- **Vérifié à l'écran** (copie de debug, touches et souris simulées, Insider 26300) : 3440×1440 en mode Barre (tiers, fusion de deux
  tiers, Windows + ← ×3, →, ↑, ↓ ×3), 1280×720 en mode Dock (moitiés), contour bleu (Nacre), violet (Aurore), petits coins et barre
  de titre sombre (Rétro + option), remplacement de l'accrochage de Windows, fermeture normale et plantage forcé (accrochage de
  Windows remis au lancement suivant).
- **Pas vérifié** : vrai clavier et vraie souris, fenêtre administrateur, plusieurs écrans, écran agrandi (125 %, 150 %), jeu en
  plein écran pendant un glissement, applis qui dessinent leur propre cadre (navigateurs : contour et coins attendus, barre non).
- **Passe d'optimisation** (21/12/2026, version normale installée, 3440×1440) : avant → après. Repos 0,31 → 0,36 s de processeur
  par minute (bruit) ; 90 changements de fenêtre 0,12 → 0,16 s (bruit) ; **6 glisser avec Maj 2,11 → 0,36 s**, mémoire privée
  +95 Mo pendant les glisser → +0, et +22 Mo gardés après → 0. Cause : le calque des zones (tout l'écran) utilisait
  `AllowsTransparency`, donc redessiné sans la carte graphique à chaque image ; il est maintenant transparent par DWM
  (`MakeSeeThrough`, comme le carrousel) et fermé après 20 s sans usage. Aussi : zones gardées en mémoire tant que l'écran et le
  modèle ne changent pas (plus de calcul toutes les 15 ms), marque « frames » de `a-remettre.json` plus réécrite à chaque clic
  sur le bureau, une seule chaîne réutilisée pour lire la classe d'une fenêtre.
- **Corrigé pendant la passe** : l'éclair de Windows + flèches était caché derrière la fenêtre rangée (donc invisible) ; il est
  par-dessus, réduit à un cadre fin (`SetWindowRgn`) pour qu'un clic dans la fenêtre l'atteigne. WPF refuse `WS_EX_LAYERED` sur une
  fenêtre sans `AllowsTransparency` (il le retire, même en bloquant `WM_STYLECHANGING`) : pas de calque « traversable » à moindre coût.
  `WindowFromPoint` ne saute jamais les fenêtres « traversables » : pour vérifier, faire un vrai clic.

## Animations des fenêtres (tâche 5) : comment s'en servir

**Choix de l'utilisateur (21/12/2026) :** ouverture **selon l'ambiance** (Nacre grandit avec un petit rebond, Aurore monte
doucement, Rétro s'ouvre en quelques images), réduction : la fenêtre **rétrécit en volant** vers son icône du dock ou de la barre,
rangement et agrandissement : la fenêtre **glisse à sa place**. En plus, **plusieurs styles au choix** dans l'onglet « Fenêtres »
(ouverture : zoom doux, monte un peu, fondu, glisse depuis le bas, rebond, rétro ; réduction : vole vers l'icône, fondu sur place,
descend et s'efface) et trois **options avancées** éteintes par défaut : « Effet génie » (`anim.genie`), « Jaillir de l'icône »
(`anim.fromicon`), « Bascule en fermant » (`anim.tilt`).

- **Principe** (`Services/WindowAnimations.cs`) : on ne touche jamais à l'intérieur des applis. Une fenêtre « hôte » transparente
  de tout l'écran (que la souris traverse) montre une **vignette DWM** de la fenêtre (`DwmRegisterThumbnail`), déplacée image par
  image ; pendant ce temps la vraie fenêtre est rendue invisible (`WS_EX_LAYERED`, opacité 0 : classe `Hidden`), puis remise à la
  fin. Fil à part (priorité haute), réglé sur l'écran par `DwmFlush` (165 images/s ici) : le fil de WPF n'est jamais bloqué,
  l'appli s'ouvre aussi vite qu'avant. Le temps de chaque image est celui où elle **sera affichée** (`Display()` : prochain
  rafraîchissement d'après `DwmGetCompositionTimingInfo`), pas l'heure du réveil du fil : le mouvement avance d'un pas égal à
  chaque image. L'hôte est posé **juste sous la barre et son verre flouté** (`Bar`, `Beneath`, fenêtres `NacreBlurBehind`) : une
  fenêtre qui part dans son icône passe derrière la barre au lieu de la recouvrir.
- **Calculs purs** (`Services/WindowFx.cs`, testés) : `WindowFxMath.Frame(effet, v, taille, fenêtre, autre, morceaux)` donne les
  morceaux à dessiner (v = 1 : à sa place, 0 : partie / sur l'icône / à l'ancienne place). Génie = 40 bandes en entonnoir, bascule
  = 24 bandes en perspective (plus de bandes : moins d'images par seconde, c'est DWM qui compose). `OpenFx`, `StepsOf`,
  `MinimizeFx`, `OpenStyles`, `MinimizeStyles` traduisent les réglages (le génie ne remplace que « Vole vers l'icône » : les
  autres choix de réduction passent avant). Durées et courbes : `Motion.WindowOpen`, `WindowClose`,
  `WindowMinimize`, `WindowRestore`, `WindowPlace`, `WindowGenie`, `WindowTilt`, adaptées au caractère de l'ambiance et au réglage
  « Animations » (réduites : tout en 160 ms ; aucune : rien ne bouge).
- **Évènements** : Windows prévient de la création, de l'affichage, du masquage, de la destruction, de la réduction, du
  dévoilement (`UNCLOAKED`, applis du Store) d'une fenêtre. Dès sa **création**, Nacre coupe l'animation de Windows pour cette
  fenêtre (`DWMWA_TRANSITIONS_FORCEDISABLED`, marche sur les fenêtres des autres) et la rend invisible : sinon l'animation
  d'ouverture de Windows se superpose à celle de Nacre (image doublée) ou la fenêtre paraît une image en entier. Filet : rendue
  visible au bout de 1,5 s si elle ne s'est pas montrée. Agrandir par le bouton de la barre de titre : `LOCATIONCHANGE`, écouté
  seulement pour l'appli au premier plan.
- **Fermeture** : une fenêtre détruite n'a plus d'image. Nacre la **photographie** quand on s'apprête à la fermer (clic sur la
  croix : `CAPTURESTART` + `WM_NCHITTEST` = `HTCLOSE` ; Alt+F4 : `KeyCommand.CloseKey` ; croix du dock, de la vue d'ensemble :
  `WindowTracker.Close`) et c'est la photo qui s'anime.
- **Réduction et retour** : la vignette d'une fenêtre réduite garde son image. La cible est l'icône (`BarWindow.IconRectOf`, lue
  par `WindowAnimations.IconOf`), sinon le bas de l'écran au milieu. Quand Nacre rend lui-même une fenêtre (dock, barre, Alt+Tab),
  il appelle `WindowAnimations.Restoring(h)` **avant** `SW_RESTORE` pour qu'elle ne paraisse pas un instant à sa place.
- **Rangement** : `WindowAnimations.Move(h, () => …)` entoure tout déplacement fait par Nacre (`WindowSnap.Move`, Windows + ↑/↓,
  `GiveBack`) : vignette à l'ancienne place, déplacement, glissement vers la nouvelle.
- **Jamais pendant un jeu ou une vidéo en plein écran** (`FullScreen.Changed` → `Refresh`) ; fenêtres administrateur : Windows
  refuse, elles gardent les animations de Windows. **Remise comme avant** : `Stop()` à la fermeture de Nacre, `Emergency()` en cas
  de plantage, marque « winanim » dans `a-remettre.json` et `RecoverAfterCrash` au lancement suivant (animations de Windows
  rendues, fenêtres restées invisibles remises). Après `Stop()`, `Refresh()` ne relance plus rien.
- **Réglages** : `WindowAnimations`, `WindowOpenStyle`, `WindowMinimizeStyle`, `WindowPlaceAnimation` (onglet « Fenêtres », dans
  `Styles.NotStyle`). Aperçu en direct : `MotionScene` (ouvre, réduit, rend, ferme puis rouvre une fausse fenêtre avec les vrais
  calculs de `WindowFxMath`), bouton « Revoir ». Changer un choix d'ouverture ou de réduction ne rejoue que cette partie
  (`motionFocus`), avec son nom écrit en bas à gauche.
- **Essai par script** : copie de debug avec `NACRE_TEST_ANIMATIONS=<fichier>` : chaque animation y écrit son effet, son nombre
  d'images, sa durée et le plus grand trou entre deux images (et chaque image manquée, l'ordre des fenêtres au-dessus de l'hôte).
  Mesure (21/12/2026) : effets simples à chaque rafraîchissement (165/s, aucun trou de plus de 6 ms) ; génie ~140/s, les images
  manquées tombent au milieu de l'entonnoir, quand Windows recompose les 40 bandes (30 bandes ne font presque pas mieux).
  La fin de chaque animation dit aussi combien de mémoire elle a créée (`Ko créés`).
- **Passe d'optimisation** (21/12/2026, version normale installée, 3440×1440 à 165 Hz) : avant → après. Repos 0,30-0,45 → 0,23-0,33 s
  de processeur par minute (rien de mesurable sur le fil des animations : il dort tant que rien ne bouge) ; scénario d'usage (3 ouvertures,
  réductions, retours, fermetures, Bloc-notes, Explorateur) 0,70 → 0,78 s, dans le bruit (0,73-0,78 s avec les animations coupées) ;
  ~5 ms de processeur par animation, inchangé. Mémoire créée par animation 7-8 Ko → 2 Ko : la liste des animations n'est plus recopiée et
  le réglage de mouvement n'est plus recréé à chaque image. Mémoire privée stable (~300 Mo, comme sans animations).
- **Vérifié à l'écran** (copie de debug, Insider 26300, 165 Hz) : 3440×1440 et 1280×720 ; ambiances Nacre (zoom avec rebond,
  ~165 images/s), Aurore (monte doucement), Rétro (6 crans) ; modes Barre et Dock (la fenêtre vole dans son icône) ; génie (~140
  images/s) et bascule ; animations réduites et aucune ; fenêtre de test, Bloc-notes, Explorateur, Calculatrice (appli du Store) :
  ouvrir, réduire, rendre, agrandir, Alt+F4, croix ; fenêtre toujours visible et à sa place à la fin.
- **Pas vérifié** : « Jaillir de l'icône » avec un vrai clic dans le dock, vrais jeux et vidéos en plein écran pendant une
  animation, fenêtre administrateur, plusieurs écrans, écran agrandi (125 %, 150 %).
- **Limites** : une fermeture sans geste visible (Ctrl+W, menu Fichier › Quitter, appli qui se ferme seule) n'est pas animée (pas
  de photo à temps) ; la vignette n'a ni l'ombre ni les coins arrondis de Windows pendant l'animation ; les applis qui se dessinent
  elles-mêmes en transparence sont laissées telles quelles.

## Volume, luminosité, capture et presse-papiers (tâche 6) : comment s'en servir

- **Choix de l'utilisateur** : indicateur dans l'île (en haut au milieu) ; luminosité par curseur dans les réglages rapides et
  Ctrl+Windows+↑/↓ ; capture complète (Impr. écran et Windows+Maj+S : zone, fenêtre, écran entier ; copiée et enregistrée dans
  Images › Captures d'écran ; vignette → annoter : stylo, surligneur, flèche, cadre, recadrer) ; Windows+V : 30 éléments, texte,
  images et fichiers, recherche, épingles gardées (chiffrées), le reste effacé quand Nacre s'arrête.
- **Touches** : `KeyLogic.Tools` (logique pure, testée) ; `KeyHook.ConfigureTools` allume chaque outil selon les interrupteurs
  (onglet « Outils » des Paramètres). Interrupteur coupé, Nacre fermé ou planté : Windows reprend la touche. En plein écran et devant
  une fenêtre administrateur, les touches restent à Windows. Commandes reçues dans `App.Tools.cs` (`OnToolKey`).
- **Niveaux** : `LevelMath` (pas de 2 % pour le son, 10 % pour la luminosité). `IslandWindow.ShowLevel` montre la jauge 1,6 s.
- **Luminosité** : `Services/Brightness.cs`, fil à part : DDC/CI (écran externe, une écriture ≈ 50 ms, seule la dernière valeur
  demandée est envoyée), sinon WMI (portables, pas essayé faute de portable), sinon le curseur n'apparaît pas.
- **Capture** : `ScreenGrab` (photo figée de l'écran par BitBlt, liste des fenêtres, dossier Captures d'écran),
  `Views/CaptureWindow.cs` (fenêtre opaque avec la photo en fond : jamais `AllowsTransparency` sur tout l'écran),
  `CaptureResult` + `CaptureThumb` (vignette 6 s), `Views/CaptureEditor.cs` (annotations, Ctrl+Z, Ctrl+C, Ctrl+S).
- **Presse-papiers** : `Services/ClipboardHistory.cs` (`AddClipboardFormatListener`), `ClipList` + `ClipRules` (logique pure,
  testée), `Views/ClipboardWindow.cs` (↑ ↓ Entrée colle dans l'appli d'avant, Échap, Suppr). **Vie privée** : rien ne quitte le PC ;
  les formats marqués par les gestionnaires de mots de passe (`ExcludeClipboardContentFromMonitorProcessing`,
  `CanIncludeInClipboardHistory` = 0, `Clipboard Viewer Ignore`) ne sont jamais gardés ; épingles dans
  `%APPDATA%\Nacre\presse-papiers.bin` chiffrées par Windows (DPAPI, lisibles seulement par cette session) ; les journaux ne notent
  jamais le contenu.
- **Fenêtres de Nacre qui doivent recevoir le clavier** (volet, capture, éditeur) : `WindowOrder.Activate`, pas `Activate()` seul
  (Windows refuse souvent, Échap n'arrivait pas).
- **Essai** : copie de debug avec `NACRE_TEST_TOUCHES=1` et `NACRE_TEST_OUTILS=<fichier>` (note ce que deviennent les touches des
  outils, jamais le contenu copié).
- **Passe d'optimisation (22/12/2026)**, même scénario avant → après, copie de debug, 3440×1440 (processeur consommé) :
  repos 0,71 → 0,47 s par minute (dans le bruit : rien ne tourne au repos, l'écoute du presse-papiers et la luminosité dorment) ;
  10 ouvertures de Windows+V avec 30 éléments 2,27 → 1,53 s ; 50 flèches dans la liste 1,09 → 0,37 s ; 5 captures de zone
  1,21 → 1,22 s et 3 de tout l'écran 1,42 → 1,17 s ; survol, volume et luminosité inchangés (~14 ms par touche de volume).
  Mémoire privée après 8 captures, une fois le ménage passé : 719 → 526 Mo (~300 Mo au démarrage) ; pointe 965 → 772 Mo.
  Les images sont toutes rendues (compté : 0 vignette, 0 photo retenue) ; le reste est le cache du pilote graphique, qui redescend
  plus tard (404 Mo relevés). Moyens : une capture n'est compressée en PNG qu'une fois (fichier et historique partagent le même,
  `ExpectOwnImage` / `AddOwnImage`) ; un morceau d'écran ne garde plus la photo entière ; ménage à la fermeture de la capture et de
  la vignette ; le volet ne fabrique que 8 cartes puis la suite en descendant (`Grow`), et n'en repeint que 2 par flèche ;
  `BitmapCache` pendant son animation (l'ombre n'est plus recalculée à chaque image).
- **Corrigé pendant la passe** : « Annuler » ne retirait plus les traits faits avant un recadrage annulé ; icône et pourcentage de la
  luminosité écrits en noir dans les réglages rapides ; pastille noire de l'éditeur invisible sur fond sombre ; une image épinglée
  pouvait revenir en double après un redémarrage (la clé est maintenant gardée avec l'épingle).
- **Vérifié à l'écran** (copie de debug) : 3440×1440 et 1280×720 ; Nacre en mode Barre, Aurore en mode Dock, Rétro en mode Barre ; son
  +/−/muet dans l'île sans l'indicateur de Windows ; luminosité réelle de l'écran au clavier et au curseur (80 → 50 → 80, relue sur
  l'écran) ; Windows+V (s'ouvre, Échap, parcours de 20 éléments au clavier, ↓ + Entrée colle dans une fenêtre d'essai), textes, fichiers
  et images, mot de passe marqué non gardé ; épingles (texte et image) retrouvées après un redémarrage, fichier illisible en clair ;
  Impr. écran et Windows+Maj+S : zone, fenêtre par un clic, écran entier ; éditeur : stylo, surligneur, flèche, cadre, recadrer,
  annuler, enregistrer ; onglet « Outils ». `--tests` : 61/61.
- **Pas vérifié** : vrai jeu en plein écran, fenêtre administrateur, écran agrandi (125 %, 150 %), plusieurs écrans, portable (WMI),
  interrupteurs de l'onglet « Outils » coupés un par un.

## Explorateur de fichiers (tâche 7) : comment s'en servir

- **Choix de l'utilisateur** : Windows+E, l'Explorateur du dock et les dossiers ouverts depuis Nacre ouvrent la fenêtre de Nacre ;
  option avancée (éteinte au départ) pour les dossiers ouverts par les autres applis, sans jamais voir la fenêtre de Windows ;
  grille ou liste, retenue pour chaque dossier (grille au départ) ; aperçu par Espace et panneau à droite ; colonne de gauche :
  favoris et disques seulement (ni récents, ni corbeille).
- **Ouvrir** : toujours par `Services/Files.cs` (`Files.Open(dossier)`, `Files.Reveal(fichier)`), jamais `explorer.exe` : il choisit entre
  Nacre et Windows selon l'interrupteur (`ThemeSettings.FileExplorer`, onglet « Outils »). Un dossier s'ouvre en onglet dans la fenêtre
  la plus récente du bureau où l'on est ; Windows+E ouvre une nouvelle fenêtre. Aucune association n'est changée dans le registre.
- **Sécurité** : toute action passe par `Services/FileOps.cs` (`IFileOperation` de Windows, fil à part) : corbeille, questions de Windows si
  un nom existe déjà, annulation (Ctrl+Z, 50 étapes au plus). Maj+Suppr demande confirmation. Ce qui a remplacé un fichier ne s'annule
  pas. Nacre ne se ferme pas (et ne se met pas à jour) au milieu d'une copie (`WaitForFiles`, `FileOps.Busy`).
- **Calculs purs, testés** : `Services/FilesMath.cs` (tri, grille, choix, historique, noms permis, glisser, annulation).
- **Affichage** : `Views/FileView.cs` ne dessine que ce qui est à l'écran ; `FileThumbs` fabrique les miniatures à la demande, sur un fil
  à part ; `FileReader` lit le dossier hors de l'interface ; les changements arrivent par Windows (aucune minuterie).
- **« Plus d'infos »** (demande de l'utilisateur, 22/12/2026) : bouton écrit en toutes lettres dans la barre de l'explorateur, pas dans les
  paramètres (« on passerait à côté »). Éteint au départ, vaut pour tous les dossiers (`FilesSettings.Details`). `Services/FileDetails.cs` lit
  dimensions, durée et nombre d'éléments, seulement pour ce qui est à l'écran, sur un fil à part, jamais pour un fichier resté dans le nuage.
- **Place libre** : écrite sous la jauge des disques (colonne et accueil), relue une seconde après un changement du dossier ou au retour
  dans la fenêtre (`SpaceSoon`).
- **Une fenêtre de Nacre qui compte comme une appli** : `WindowTracker.SetOwn(h, true)` ; dock, Alt+Tab, rangement, habillage et
  animations la prennent alors comme les autres (icône de l'Explorateur). `WindowAnimations.Born` puis `Drawn` pour son ouverture.
- **Reprise des autres applis** (`Services/ExplorerTakeover.cs`, option `files.takeover`) : la fenêtre de Windows est rendue invisible, on
  lui demande son dossier, Nacre l'ouvre et la ferme. Voir « Points délicats » du `CLAUDE.md`.
- **Vérifié à l'écran** (copie de debug, dossier d'essai) : 3440×1440 et 1280×720, fenêtre étroite ; Nacre, Aurore et Rétro, en Dock et en
  Barre (`--ambiances` photographie aussi la fenêtre de fichiers) ; créer, renommer, copier, déplacer à la souris, corbeille, et tout
  annuler ; nom déjà pris : Windows demande, rien n'est écrasé ; dossier de 20 000 fichiers ; recherche dans les sous-dossiers ; aperçu
  d'image, de texte et de son ; onglets ; réduire, Alt+Tab, agrandir, ranger, fermer, avec leurs animations (plus grand trou 6 ms) ;
  quitter pendant une copie de 20 000 fichiers : Nacre attend la fin ; reprise : 4 ouvertures, fenêtre de Windows jamais visible (relevé
  toutes les 15 ms environ) ; corbeille laissée à Windows ; interrupteur coupé et arrêt forcé : Windows reprend la main. `--tests` : 72/72.
- **Pas vérifié** : clé USB, disque réseau, OneDrive, vidéo, suppression définitive, glisser vers ou depuis une autre appli, clic sur
  l'icône de l'Explorateur dans le dock, écran agrandi (125 %, 150 %), plusieurs écrans.
- **Pas prévu pour l'instant** : changer l'ordre des onglets, glisser des fichiers depuis une archive zip ou un e-mail.
- **Passe d'optimisation (22/12/2026)**, même scénario avant → après, copie de debug, 3440×1440 (processeur consommé) :
  fichier qui grossit pendant 10 s dans un dossier ouvert de 20 000 fichiers 1,03 → 0,50 s, et fenêtre réduite 1,19 → 0,08 s ;
  60 crans de molette 0,56 → 0,27 s ; 40 flèches 0,86 → 0,53 s ; 200 photos parcourues 1,02 → 0,48 s ; 10 changements de dossier
  2,84 → 2,58 s (surtout la frappe de l'adresse). Inchangés : repos fenêtre ouverte (0,09 s en 15 s), ouverture + fermeture
  (~0,1 s), dossier de 20 000 fichiers (0,38 s). Mémoire privée stable après 20 ouvertures (~311 Mo, ~300 Mo au démarrage).
  Une seule série avant et après : les petits écarts sont dans le bruit. Moyens : `FileSort.Renew` (les fichiers inchangés gardent
  leur place, seuls les nouveaux sont triés, hors du fil de l'interface ; rien de neuf = rien de redessiné) ; `ReadSoon` espace les
  relectures selon leur coût et attend le retour d'une fenêtre réduite ; `RedrawChanged` ne redessine que ce qui change d'aspect.
- **Ce qui ne s'améliore pas** : copier des milliers de petits fichiers (4 000 en 20 s, ~4,8 ms chacun). C'est `IFileOperation` :
  même coût dans un programme témoin sans Nacre, un par un ou en un lot, avec ou sans fenêtre d'avancement, avec d'autres options.
  Une copie directe serait plus rapide, mais perdrait les questions en cas de conflit et l'annulation : écartée.
  Un changement fait par un autre programme s'affiche après ~1,15 s (avant comme après) : Windows regroupe ses avis.

## Menus clic droit (tâche 8) : comment s'en servir

- **Choix de l'utilisateur** : menu d'un fichier en « boutons + liste » (couper, copier, renommer, partager, corbeille en haut) ; les
  lignes des autres applis dans un sous-menu « Autres applis », avec « Menu complet de Windows » en bas ; Maj + clic droit : le menu de
  Windows tout de suite ; menu du bureau complet et rangé ; ailleurs, seulement les coins des menus classiques (option avancée, éteinte).
- **Faire un menu** : `new ContextMenu()` puis `menu.Add / Sub / Tile / Line / Fill / Done` et `menu.Show(...)` (`Views/Menus.cs`). Le dessin
  (icône ou coche, raccourci, sous-menus, ombre) est dans `App.xaml` et vaut pour **tous** les menus de Nacre ; apparition (`Motion`) et
  clavier sont branchés par `Menus.Init`. `Fill` : lignes cherchées à l'ouverture du sous-menu (« Chargement… » en attendant).
- **Noms d'applis ou de fichiers dans un menu** : toujours `MenuMath.Plain` (sinon un « _ » devient un raccourci souligné).
- **Clavier** : touche Menu (au relâchement) ou Maj + F10, flèches, Entrée, Échap (`Menus.IsMenuKey`, branché sur PreviewKeyDown et PreviewKeyUp).
- **Lignes des autres applis** : `Services/ShellMenu.cs` parle à un second `Nacre.exe --menu-windows` (`Native/ShellMenuHost.cs`), lancé à
  la demande et arrêté avec le menu : une extension qui plante ou se bloque (8 s au plus) n'emporte pas Nacre. Les lignes que Nacre a
  déjà sont retirées par `MenuMath.Others` (calcul pur, testé). « Ouvrir avec », « Nouveau » et « Partager » : `Services/FileApps.cs`.
- **Interrupteur** « Menus complets de Nacre » (Paramètres › Outils, `ThemeSettings.Menus`) : coupé, le menu des fichiers est celui de
  Windows et celui du bureau redevient court.
- **Ailleurs** (`Services/MenuCorners.cs`, option `menus.corners`) : Windows laisse changer les coins des menus classiques, rien d'autre
  (essayé : la couleur du contour est acceptée mais ne se voit pas). Les menus modernes (Explorateur de Windows, navigateurs, applis du
  Store) sont dessinés par leur appli. Les remplacer demanderait d'injecter du code dans chaque appli : écarté (antivirus, plantages).
- **Essai** : `Nacre.exe --menus <dossier> [fond]` photographie les menus (bureau, appli, fichier, ouvrir avec, vide d'un dossier) dans
  chaque ambiance, en Dock et en Barre.
- **Vérifié à l'écran** (copie de debug, 3440×1440, dossier d'essai) : les trois ambiances en Dock et en Barre ; touche Menu, Maj + F10,
  flèches entre boutons et lignes, sous-menus, Échap ; nouveau fichier texte prêt à renommer ; « Créer un raccourci » lancé depuis « Autres
  applis » ; corbeille puis annuler ; fenêtre Partager ; menu de Windows par Maj + clic droit ; menu du bureau, y compris dans un coin de
  l'écran ; interrupteur coupé ; coins droits sur le menu d'un programme d'essai. `--tests` : 81/81.
- **Pas vérifié** : petit écran et écran agrandi (125 %, 150 %), plusieurs écrans, changer d'ambiance ou de fond depuis le menu du bureau,
  ouvrir un fichier par « Ouvrir avec », envoi réel par « Partager », menus des widgets et de l'île (même dessin, pas ouverts un par un),
  extensions d'antivirus ou de OneDrive.
- **Limites** : un menu ouvert à la souris ne réagit pas à Début et Fin tant qu'une flèche n'a pas choisi une ligne ; « Autres applis »
  met 0,4 à 0,5 s à se lire (Windows charge alors les autres applis), en partie avant que le sous-menu s'ouvre.
- **Passe d'optimisation (22/12/2026)**, même scénario avant → après, version publiée (pas la copie de debug), 3440×1440 (processeur
  consommé par Nacre ; avant : moyenne de deux séries, après : une série) : 15 ouvertures du menu d'un fichier 1,50 → 1,11 s ;
  10 du menu du bureau 0,67 → 0,48 s ; 5 « Autres applis » 1,18 → 0,81 s ; 5 « Ouvrir avec » 0,78 → 0,58 s ; repos et flèches inchangés
  (dans le bruit). Mémoire privée à la fin 319-330 → 309 Mo (~285 Mo au démarrage). Attente entre le survol d'« Autres applis » et ses
  lignes : 0,92 → 0,57 s, dont ~0,4 s de délai normal de Windows avant d'ouvrir un sous-menu (6 essais chacun, écarts < 30 ms). Moyens :
  le menu est une image toute faite pendant son apparition (`BitmapCache`, l'ombre n'est plus recalculée) ; la lecture commence dès
  qu'on s'arrête sur la ligne (`Menus.Soon`, 60 ms).
- **Ce qui ne s'améliore pas** : la lecture elle-même (~0,46 s pour un fichier, dont 0,05 s de démarrage du petit programme ; le reste, ce
  sont les extensions chargées par Windows). Compiler Nacre d'avance (ReadyToRun) n'y change rien et ajoute 70 Mo : écarté.
- **Pour la tâche 9** : partir de `Menus` pour tout menu, et de `--menus` pour en vérifier l'aspect. Si le verrouillage Nacre se
  fait, fermer d'abord les menus ouverts : ils passent devant les autres fenêtres.

## Assemblage final (tâche 9) : comment s'en servir

**Choix de l'utilisateur (22/12/2026) :** accueil en quatre étapes au premier lancement ; tout est allumé, y compris après une mise
à jour, avec une fenêtre « Nouveautés » montrée une fois ; un gardien remet Windows si Nacre disparaît ; pilote d'écran virtuel
installé le temps d'un essai, puis retiré.

- **Accueil et nouveautés** : `Services/Welcome.cs` (`Settings.Seen`), `Views/WelcomeWindow.cs`. À la prochaine version qui a quelque
  chose à montrer : changer `Welcome.News` et la liste de la fenêtre.
- **Gardien** : `Services/Guardian.cs`. **Signaler un bug** : `Services/BugReport.cs`. **Écrans** : `Services/Screens.cs`.
- **Bug corrigé, à ne pas refaire** : la barre restait derrière le bureau après une vidéo en plein écran. Windows répondait « fait »
  sans la remettre devant : passer par `PutInFront`. Pris sur le fait chez l'utilisateur, jamais reproduit dans une Chrome d'essai ;
  il a confirmé la correction dans son navigateur.
- **Vérifié** : 36 interrupteurs éteints puis rallumés un à un (tous les onglets sauf « Jeux ») ; 1280×720, 1366×768, 1920×1080,
  2560×1440 et 3440×1440 ; 100, 125 et 150 % ; deux écrans (pilote virtuel, à droite puis à gauche, 100 et 150 %) : plein écran
  sur chacun, barre de Windows sur le second, rangement au clavier, relance, écran débranché ; passage de la v1.3.2 à la v1.4 sans
  réglage perdu ; arrêt brutal : la barre de Windows revient.
- **Mesures** : tableau « Consommation » du `README.md`. Avant / après cette tâche, mêmes conditions, 2 séries : démarrage 4,5 → 4,7 s,
  repos 1,75 → 1,84 % d'un cœur, mémoire réservée 308 → 317 Mo, vive 75 → 81 Mo (gardien compris).
- **Pas vérifié** : vrai jeu en plein écran « exclusif », portable (batterie, luminosité WMI), deux vrais écrans physiques, page
  « Signaler un bug » remplie vue avec un compte GitHub connecté, effet réel de chaque interrupteur (seulement l'aller-retour).

## Limites à garder en tête

- L'écran de verrouillage avec mot de passe, les demandes d'autorisation administrateur et Ctrl+Alt+Suppr restent ceux
  de Windows. Nacre ne cherche pas à les remplacer.
- Les barres de titre et les boutons des autres applis leur appartiennent.
- Les fenêtres lancées en administrateur peuvent refuser d'être déplacées ou habillées par Nacre : prévoir ce cas.
- Les fonctions de Windows non documentées (bureaux virtuels notamment) changent selon les versions : les isoler dans
  un fichier à part et revenir au comportement de Windows si elles manquent.
