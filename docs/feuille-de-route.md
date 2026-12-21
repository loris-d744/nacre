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
| 1 | **La base : ambiances et animations** | Ambiances complètes (elles prolongent les styles existants), animations communes, détection « jeu en cours », emplacement des options avancées dans les Paramètres | Fait (19/12/2026, à essayer par l'utilisateur, pas encore publié) |
| 2 | **Alt+Tab et vue d'ensemble** | Sélecteur de fenêtres avec aperçus en direct, vue de toutes les fenêtres ouvertes | Fait (20/12/2026, à essayer par l'utilisateur, pas encore publié) |
| 3 | **Bureaux virtuels** | Passage animé d'un bureau à l'autre, création, déplacement des fenêtres, indicateur dans le dock et la barre | À faire |
| 4 | **Rangement et habillage des fenêtres** | Zones d'accrochage, raccourcis, coins et bordures aux couleurs de l'ambiance | À faire |
| 5 | **Animations des fenêtres** | Ouverture, fermeture, réduction vers le dock ; effets poussés dans les options avancées | À faire |
| 6 | **Volume, luminosité, capture, presse-papiers** | Indicateurs à l'écran, outil de capture, historique du presse-papiers | À faire |
| 7 | **Explorateur de fichiers** | Fenêtre de fichiers Nacre : navigation, aperçus, onglets, opérations sûres (corbeille, annulation) | À faire |
| 8 | **Menus clic droit** | Menus au style Nacre sur le bureau et dans l'explorateur Nacre ; ailleurs, seulement ce que Windows permet | À faire |
| 9 | **Assemblage final** | Premier lancement « nouveau PC », cohérence de l'ensemble, légèreté, vérification de tous les interrupteurs | À faire |

**Dépendances :** la 1 passe avant toutes les autres ; la 3 réutilise la vue d'ensemble de la 2 ; la 5 vient après la 4 ;
la 8 vient après la 7 ; la 9 en dernier.

**Mis de côté pour l'instant** (non retenu dans les priorités) : écran d'accueil à l'ouverture de session, écran de veille,
menu arrêter/redémarrer plein écran. Plusieurs écrans et thème clair : voir « À venir » dans le `README.md`.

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
- **À la prochaine version** : le `README.md` et `docs/captures/parametres-styles.png` décrivent encore l'onglet « Styles » de la v1.3.2.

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
- **À la prochaine version** : présenter ces nouveautés et l'onglet « Fenêtres » dans le `README.md`.

## Limites à garder en tête

- L'écran de verrouillage avec mot de passe, les demandes d'autorisation administrateur et Ctrl+Alt+Suppr restent ceux
  de Windows. Nacre ne cherche pas à les remplacer.
- Les barres de titre et les boutons des autres applis leur appartiennent.
- Les fenêtres lancées en administrateur peuvent refuser d'être déplacées ou habillées par Nacre : prévoir ce cas.
- Les fonctions de Windows non documentées (bureaux virtuels notamment) changent selon les versions : les isoler dans
  un fichier à part et revenir au comportement de Windows si elles manquent.
