# Nacre — notes pour Claude

Bureau personnalisé pour Windows 11 qui remplace la barre des tâches : dock façon Mac, deux petits docks
dans les coins, widgets, heure, recherche, panneau applis et jeux, menu de jeux plein écran, réglages rapides.

Anciennement **MonBureau** (renommé en v1.2). Nacre reprend tout seul `%APPDATA%\MonBureau` (réglages) et son
installateur retire l'ancienne installation. La page GitHub s'appelle maintenant `loris-d744/nacre` : les v1.1 (ancienne adresse) ne se mettent pas à jour seules.

## Façon de travailler

- **Répondre en français**, avec des mots simples et sans jargon : l'utilisateur n'est pas développeur.
- Le dépôt GitHub est **public** : jamais de clé, de mot de passe, d'adresse e-mail ni d'info perso dans le code,
  les commits, le README ou les notes de release.
- La clé Steam vit uniquement dans `%APPDATA%\Nacre\settings.json`. Ne jamais l'afficher ni la copier :
  dans ce fichier, ne lire que les champs utiles.
- **Commits** : l'utilisateur reste l'auteur (l'e-mail no-reply GitHub est déjà configuré dans le dépôt).
  Ne pas utiliser `--author`. Finir le message par la ligne `Co-Authored-By:` de Claude.
- **Une session par grande tâche**, qui commence par poser ses questions à l'utilisateur sous forme de **QCM** avant de coder.
  Quand l'utilisateur a validé la tâche, la même session fait une **passe d'optimisation** (processeur et mémoire,
  chiffres avant/après) avant la tâche suivante : règle 8 de `docs/feuille-de-route.md`.
- Branche de Claude : `v1-bureau` (pas de `main`). On commit et on pousse directement dessus.
- **Gemini travaille aussi sur le projet** : les thèmes et leurs fonds, sur la branche `themes`, dans le dossier voisin `mon-bureau-themes`
  (*git worktree*). Règles communes : `AGENTS.md` ; mode d'emploi des thèmes : `docs/guide-themes.md`. Ne pas créer de thème à sa place (sauf demande de l'utilisateur) ni
  pousser sur `themes`. Quand l'utilisateur a validé un thème : relire et tester sa demande de fusion (images : licence, poids), puis la
  fusionner. Regarder aussi la section « Demandes à la mécanique » du guide.
- Ne pas déplacer de force un tag déjà publié : faire une nouvelle version (v1.02, v1.03…).
- N'arrêter que les programmes qu'on a soi-même lancés.

## Structure

- `src/Nacre` : appli WPF .NET 8 (`net8.0-windows10.0.19041.0`), dépend de ManagedShell.
  - `Views/BarWindow*` : le dock et les petits docks (masquage auto, coins, réduction sur écran étroit). `BarWindow.Bar.cs` : le style « Barre » façon Windows (même fenêtre, AppBar en haut ou en bas, collée ou flottante).
  - `Views/BarElements.cs` : les boutons partagés par les petits docks et la barre (corbeille, alimentation, icônes cachées, langue, réseau, son, cloche, applis, recherche, heure…).
  - `Views/BarEditor.cs` : le mode disposition de la barre (palette, glisser-déposer calé sur la grille, poignée de largeur, Échap = Annuler).
  - `Services/BarLayout.cs` : la disposition de la barre (`BarItem` : ancre gauche/centre/droite, écart et largeur en cases) et la grille invisible `BarGrid` (calcul pur, sans chevauchement).
  - Base commune (ambiances, `Services/Motion.cs`, `FullScreen.cs`, `Advanced.cs`, `Backdrops.cs`) : mode d'emploi dans
    `docs/feuille-de-route.md`. Toute nouvelle fenêtre ou animation passe par elle.
  - `Services/Styles.cs` : ambiances (l'apparence), dispositions (dock ou barre), styles perso, fichiers `.nacre-style` (jamais de donnée perso : pour un mini-widget, seul `kind` est exporté).
  - Fonds d'écran : `Services/Wallpapers.cs` (catalogue, recadrage), `Backdrops.cs` (images et dessins), `Views/SettingsWindow.Wallpapers.cs`
    (l'onglet), `Assets/Fonds` + `Vignettes` (**une vignette par image**, testé) et `ORIGINES.md` (licences). Mode d'emploi dans `docs/feuille-de-route.md`.
  - Fonds en ligne : `Services/OnlineWallpapers.cs` (Wallhaven), `SearchWords.cs` + `Assets/mots.txt` (traduction des mots), `Views/SettingsWindow.Online.cs`.
    Toujours « tout public » (`purity=100`), jamais de téléchargement automatique, jamais d'image de Wallhaven dans le dépôt.
  - `Program.cs` + `Services/Guardian.cs` : le **gardien** (`Nacre.exe --gardien <pid>`), second petit programme lancé avant de cacher la barre
    de Windows : si Nacre disparaît sans avoir dit au revoir (évènement `Nacre.Propre.<pid>`), il remet barre, animations et rangement.
  - Accueil et nouveautés : `App.Welcome.cs`, `Services/Welcome.cs` (`Settings.Seen` : null = vient d'une ancienne version, "" = premier
    lancement), `Views/WelcomeWindow.cs`. À chaque version avec des nouveautés à montrer : changer `Welcome.News`.
  - `Services/BugReport.cs` : « Signaler un bug » (page GitHub préremplie, modèle `.github/ISSUE_TEMPLATE/bug.yml`, mêmes `id`). Jamais de
    nom, de chemin, de titre de fenêtre, de clé ni de contenu d'`erreurs.log`.
  - `Services/Screens.cs` : tout ce qui dépend du nombre d'écrans, de leur taille et de leur échelle. Nacre vit sur l'écran principal ; la
    barre de Windows reste sur les autres. L'échelle change → Nacre se relance une fois (une appli garde celle de son lancement).
  - `Services/SelfTests.cs` : `Nacre.exe --tests <fichier>` écrit PASS / FAIL par test puis `TOTAL x/y` (logique de la grille et des styles, sans fenêtre).
  - `Views/DesktopWindow*` : le bureau (heure, widgets, panneau applis et jeux).
  - `Views/GameMenuWindow*` : le menu de jeux plein écran (manette et clavier).
  - Explorateur de fichiers : `App.Files.cs`, `Services/Files.cs` (**toujours** ouvrir un dossier par `Files.Open` / `Files.Reveal`),
    `FilesMath.cs` (calculs purs, testés), `FileOps.cs` (opérations de Windows, corbeille, annulation), `FileReader.cs`, `FileThumbs.cs`,
    `ExplorerTakeover.cs` (option avancée), `Native/ShellFiles.cs`, `Views/FilesWindow*.cs`, `FileView.cs` (grille et liste),
    `QuickLook.cs` (Espace), `FileMenu.cs` (son menu clic droit), `Services/Zips.cs` (zip montrés comme un dossier, en lecture seule). Mode d'emploi dans `docs/feuille-de-route.md`.
  - Menus clic droit : `Views/Menus.cs` (**toujours** passer par lui pour un menu ; dessin dans `App.xaml`), `Services/MenuMath.cs` (calculs
    purs, testés), `ShellMenu.cs` + `Native/ShellMenuHost.cs` (lignes des autres applis, lues par un second `Nacre.exe --menu-windows`),
    `FileApps.cs` (ouvrir avec, nouveau, partager), `MenuCorners.cs` (option avancée). `Program.cs` : le point d'entrée, qui choisit
    entre Nacre et ce second programme. Mode d'emploi dans `docs/feuille-de-route.md`.
  - Volume, luminosité, capture, presse-papiers : `App.Tools.cs`, `Services/ToolsMath.cs` (calculs purs, testés), `Brightness.cs`,
    `ScreenGrab.cs`, `ClipboardHistory.cs`, `Views/CaptureWindow.cs`, `CaptureEditor.cs`, `ClipboardWindow.cs`. Mode d'emploi dans
    `docs/feuille-de-route.md`. L'historique du presse-papiers ne quitte jamais le PC et n'est jamais écrit dans un journal.
  - `Views/SettingsWindow.cs` : les paramètres, 10 onglets (Général, Ambiances, Fond d'écran, Apparence, Dock et barre, Bureau, Fenêtres, Outils, Île et notifications,
    Jeux, plus « Options avancées » quand il y en a ; `PageName` accepte encore les anciens noms). `SettingsWindow.Previews.cs` : cartes, interrupteurs et aperçus en direct
    (dock et verre, barre, horloge, île), redessinés à chaque réglage. `Views/Dialogs.cs` : `DarkWindow`, base des fenêtres.
  - Alt+Tab et vue d'ensemble : `App.Switching.cs` (branchement), `Views/SwitcherWindow.cs` (carrousel), `Views/OverviewWindow.cs`,
    `Views/LiveTile.cs` (aperçu en direct), `Services/KeyHook.cs` + `KeyLogic.cs` (clavier), `WindowOrder.cs`, `WindowLayout.cs`.
    Mode d'emploi dans `docs/feuille-de-route.md`.
  - Rangement et habillage des fenêtres : `Services/SnapZones.cs` (calculs purs), `Services/WindowSnap.cs` (glisser avec Maj,
    Windows + flèches, `Recovery` : ce qu'il faut remettre après un plantage), `Views/SnapOverlay.cs` (zones à l'écran),
    `Services/WindowFrames.cs` (contour, coins, barre de titre par DWM). Mode d'emploi dans `docs/feuille-de-route.md`.
  - Animations des fenêtres : `Services/WindowFx.cs` (calculs purs, testés), `Services/WindowAnimations.cs` (vignettes DWM
    animées sur un fil à part, vraie fenêtre invisible pendant ce temps). Mode d'emploi dans `docs/feuille-de-route.md`.
  - Bureaux virtuels : `Services/VirtualDesktops.cs` (**seul** fichier avec les fonctions cachées de Windows, repli si la version
    n'est pas comprise), `Services/Desks.cs` (liste, actions, `DeskMath`), `Views/DesktopSlide.cs` (glissement). Mode d'emploi dans
    `docs/feuille-de-route.md`.
  - `Views/Ink.cs` : l'encre (textes, icônes, voiles), blanche ou noire selon `Theme.Light`. **Jamais** `Brushes.White` pour un texte : `Ink.Full`.
    Pinceaux partagés : ne pas les figer (`Freeze`), fil de l'interface seulement.
  - `Views/Glass.cs` + `BlurBehind.cs` : l'effet verre (flou réel de Windows sous les verres flottants).
  - `Views/SafeArea.cs` : adaptation à l'écran. `Side()` garde le contenu dans une zone 16:9 centrale
    (écrans ultra-larges) ; `Fit` réduit l'heure et le menu de jeux sur les petits écrans.
  - `Services/Library.cs` : applis, jeux et dock (pas de doublons ; `FindApp` relie une fenêtre à son appli).
  - `Services/Settings.cs` : réglages enregistrés dans `%APPDATA%\Nacre\settings.json`.
  - `App.xaml.cs`, `App.Showcase.cs` : démarrage et modes en ligne de commande.
  - `Lang/{en,zh,ru}.json` + `Services/L.cs` : traductions, rangées par texte français. Les textes fixes
    sont traduits tout seuls à l'affichage ; ceux avec des nombres passent par `T("… {0} …", n)`.
  - `Services/Updater.cs` : mises à jour depuis les Releases GitHub. Pour tester : lancer la copie de debug avec
    la variable d'environnement `NACRE_VERSION_TEST=1.0` (vérifie au bout de 5 s et installe la dernière version).
- `release/` : modèles du zip (LISEZ-MOI, scripts `.cmd` d'installation, de désinstallation et de secours).
- `scripts/creer-release.ps1` : construit le zip dans `artifacts/`.
- `docs/captures/` : captures d'écran du README.

## Construire, lancer, tester

- Build : `dotnet build src/Nacre -c Debug`.
- Exe de debug : `src/Nacre/bin/Debug/net8.0-windows10.0.19041.0/Nacre.exe`.
- Copie installée : `%LOCALAPPDATA%\Programs\Nacre\Nacre.exe`. Une seule instance tourne à la fois :
  lancer `Nacre.exe --quitter` sur la copie installée avant de lancer celle de debug, puis relancer
  la copie installée à la fin avec `schtasks /run /tn Nacre` (sa tâche de démarrage). **Jamais avec `Start-Process`** :
  les programmes lancés depuis le terminal de Claude sont arrêtés quand Claude a fini de travailler (Nacre « plante »
  sans aucune trace : ni `erreurs.log`, ni rapport Windows).
- Modes utiles :
  - `--diagnostic <fichier>` : liste les jeux, les applis, le dock et les fenêtres ouvertes.
  - `--vitrine <dossier>` : réduit les fenêtres, ajoute des widgets de démo, prend 14 captures de l'écran
    (bureau, widgets en disposition, île, notifications, dock, son, réglages rapides, icônes cachées, applis, jeux, apparence, réglages de l'île, barre en aperçu, menu de jeux) avec musique et notifications de démo, puis quitte.
  - `--parametres <dossier>` : image de chaque onglet des paramètres (jamais « Jeux », qui contient la clé Steam), fenêtre de Nacre
    seule (sans le reste de l'écran) et page entière ; n'enregistre rien, puis quitte. Sert aux captures `docs/captures/parametres-*.png`.
  - `--menus <dossier> [retro]` : photographie les menus clic droit dans chaque ambiance, en Dock et en Barre ; n'enregistre rien, puis quitte.
  - `--ambiances <dossier> [retro]` : photographie chaque ambiance en mode Dock et en mode Barre ; n'enregistre rien, puis quitte.
- **Dossier de réglages d'essai** : copie de debug avec `NACRE_TEST_DOSSIER=<dossier>` : les vrais réglages ne sont jamais touchés.
- Avant un test qui change les vrais réglages, sauvegarder `settings.json` et le remettre après.
- Pour tester d'autres résolutions : changer la résolution juste le temps du test (ChangeDisplaySettings,
  sans l'enregistrer), et toujours la remettre ensuite dans un `finally`.
  Testé de 1280×720 à 3440×1440.

## Publier une version

1. Monter `<Version>` et `<InformationalVersion>` dans `src/Nacre/Nacre.csproj`, ainsi que le nom du zip
   et le numéro de version dans `README.md`.
2. `powershell -ExecutionPolicy Bypass -File scripts\creer-release.ps1` → `artifacts\Nacre-vX.YY.zip`.
3. Tester : extraire le zip, lancer `fichiers\installer.ps1 -SansPause`, vérifier que la version installée tourne.
4. Commit, push, puis `gh release create vX.YY artifacts/Nacre-vX.YY.zip --target v1-bureau --notes-file …`
   (notes en français : Nouveau, Corrigé, Installer).
5. La publication lance `.github/workflows/construire.yml` sur GitHub : une fois SignPath configuré
   (voir `docs/signature.md`), il remplace le zip par une version signée, après approbation dans SignPath.

- Corriger une version déjà publiée sans en créer une nouvelle (seulement si l'utilisateur le demande) :
  refaire le zip, le tester, puis `gh release upload vX.YY artifacts/Nacre-vX.YY.zip --clobber` ; notes avec
  `gh release edit vX.YY --notes-file …`. Le tag ne bouge pas.

## Où on en est

- Dernière version publiée : **v1.5** (fonds d'écran, recherche en ligne, widgets lisibles). La v1.4 : (fin du projet « un nouveau PC » : ambiances, fichiers, Alt+Tab, bureaux, menus, capture, gardien…). Numéros de version : toujours `1.3.1`, `1.4`… (jamais
  `1.31` : la mise à jour compare chaque nombre, `1.31` passerait devant `1.4`). `Nacre.exe --tests` doit donner `TOTAL 101/101`.
- **Grand projet terminé** (tâches 1 à 9) : refaire presque toute l'interface de Windows (« un nouveau PC »). Tâches, ordre, choix de
  l'utilisateur et avancement : `docs/feuille-de-route.md`, à lire au début de chaque session et à mettre à jour à la fin.
- Limites connues et idées à venir : voir les sections correspondantes du `README.md`
  (entre autres : un seul écran géré, plusieurs écrans à venir).
- Signature (SignPath) : la demande et la création du compte sont à faire par l'utilisateur lui-même.

## Points délicats (déjà rencontrés)

### Icônes cachées (`Views/ShellWidgets.cs`)
- Le volet est un `Popup` WPF (`StaysOpen=false`) : il se ferme dès qu'une autre fenêtre prend la main.
  `HoldFlyout` le garde ouvert tant que le menu clic droit d'une appli est ouvert.
- Certaines applis (Xbox : `XboxPcTrayMenuHost`) ouvrent leur menu hors de l'écran. `BringMenuOnScreen`
  ramène la fenêtre au premier plan au-dessus de l'icône si elle dépasse de l'écran virtuel.

### Éclairage nocturne (`Views/QuickSettings.cs` : `NightLight`, `ModernNightLight`)
- Sur les Windows récents (Insider 26300, déc. 2026), Windows **n'utilise plus** la valeur du registre
  CloudStore `…bluelightreductionstate`. Les nouvelles clés `{guid}$…bluelightreductionstateperdevice`
  ne bougent pas non plus, et basculer dans les Paramètres ne change **rien** dans le registre ni dans
  aucun fichier. `SettingsHandlers_Display.dll` (GetSetting / SetValue / Invoke) n'atteint que l'ancien
  réglage quand on l'appelle hors des Paramètres. Inutile de refouiller ces pistes.
- Solution retenue : ouvrir `ms-settings:nightlight` **cachée** et appuyer sur le bouton par UI Automation
  (AutomationId `SystemSettings_Display_BlueLight_ManualToggleOn_Button` / `…ManualToggleOff_Button`,
  identiques dans toutes les langues), puis fermer la page si elle n'était pas déjà ouverte.
  - La fenêtre se cache dès sa création grâce à `SetWinEventHook` (EVENT_OBJECT_CREATE…SHOW) : sur la
    `ApplicationFrameWindow`, styles `WS_EX_LAYERED | WS_EX_TOOLWINDOW` et opacité 0, puis déplacée à -32000.
  - **Ne toucher que la `ApplicationFrameWindow`** : rendre transparente la CoreWindow de SystemSettings
    casse UI Automation (la page reste ouverte et invisible ; il a fallu la fermer avec WM_CLOSE).
  - La page Paramètres se reconnaît parce qu'UI Automation y trouve un enfant du processus SystemSettings
    (la recherche par AUMID ou par FindWindowEx d'une CoreWindow n'a pas marché).
  - Fil STA dédié, priorité haute, boucle de messages avec `MsgWaitForMultipleObjectsEx` pour réagir tout de suite.
  - `WindowTracker.Ignore(h, true)` empêche l'icône d'apparaître dans le dock pendant l'opération.
  - Le volet des réglages rapides reste ouvert pendant l'opération (`StaysOpen` forcé puis rendu).
  - L'état allumé/éteint ne se lit plus : Nacre le garde en mémoire.
  - Les animations des fenêtres rendaient son opacité à la page cachée (visible ~350 ms) : toute fenêtre que Nacre cache exprès doit
    être connue de `WindowTracker.IsSecret` (`Ignore`, ou `OpeningSecretly` avant même qu'elle existe). Essai : copie de debug avec
    `NACRE_TEST_NUIT=<fichier>` (bascules, temps visible : doit rester à 0 ms ; le défaut ne se voyait qu'une fois sur deux).
  - Sur les anciens Windows (pas de clé `…perdevice`), on garde l'ancienne méthode par le registre.

### Lancement au démarrage (`App.SetStartWithWindows`)
- Sur Insider 26300, l'Explorateur **saute sans rien dire** l'entrée `HKCU\…\Run` de Nacre (journal
  `Microsoft-Windows-Shell-Core/Operational`, événements 9705-9708 : l'entrée n'est jamais exécutée), même avec
  la marque « autorisé » (`Explorer\StartupApproved\Run`, 1er octet pair). Cause inconnue.
- Solution : en plus de `Run` et de la marque, une **tâche planifiée « Nacre »** à l'ouverture de session
  (`schtasks /create /xml`, sans droits admin, priorité 4). Pas créée si l'utilisateur a désactivé Nacre
  dans le Gestionnaire des tâches. Le désinstalleur la supprime.

### Barre (`Views/BarWindow.Bar.cs`, `Views/BarEditor.cs`)
- La palette de l'éditeur est un `Popup` qui appartient à la fenêtre de la barre : **ne jamais la passer « non topmost »**
  ni `HWND_BOTTOM` (Windows entraîne alors la barre elle-même derrière le bureau, vu à l'écran). Quand une autre appli
  passe devant (`SetWinEventHook` EVENT_SYSTEM_FOREGROUND), la palette se cache (`IsOpen = false`) ; un clic sur la barre
  la ramène. Échap passe par un crochet clavier bas niveau, seulement quand Nacre est devant.
- Barre en haut : la zone de travail commence sous la barre ; le bureau (`DesktopWindow.FitToWorkArea`) décale ses
  boutons du haut, l'heure et les widgets de `WorkArea.Top`.
- Mode Dock et mode Barre partagent `BarWindow` : `IsBarMode` lit `Theme.Current.BarMode`. Un aperçu sans enregistrer
  passe par `PreviewItems` (styles essayés, `--vitrine`) ou `EditingItems` (éditeur).

- **Plein écran** : ne jamais se fier au seul message `ABN_FULLSCREENAPP` de Windows : en sortant d'une vidéo YouTube (Chrome), il
  n'arrive pas toujours comme prévu et la barre de la v1.3.2 restait derrière le bureau. `FullScreen` regarde la vraie fenêtre, et
  `BarWindow.KeepInFront` remet la barre devant si elle n'y est plus.

- **Mettre une fenêtre de Nacre devant** : toujours `PutInFront` (`NativeMethods.cs`). WPF rattache nos fenêtres à une propriétaire
  invisible ; `SetWindowPos(HWND_TOPMOST)` sans `NOOWNERZORDER` peut répondre « fait » **sans rien faire** : la barre restait derrière le
  bureau après une vidéo en plein écran, seulement chez l'utilisateur, jamais dans une Chrome d'essai.
- **Taille de l'écran** : au premier avertissement, WPF donne encore l'ancienne taille. Passer par `Screens.OnResize` (rappelle 0,7 s après).

### Alt+Tab (`Services/KeyLogic.cs`, `Views/SwitcherWindow.cs`)
- Tab est retenu par Nacre : Windows ne voit alors que « Alt + Maj », et **change la langue du clavier** quand on les relâche.
  D'où la touche vide (`Mask`) glissée juste avant le relâchement de Maj ou d'Alt pendant un choix.
- Cliquer dans le carrousel pouvait lui donner la main, ce qui annulait le choix : il répond `MA_NOACTIVATE` et ignore sa propre fenêtre.
- Fenêtre administrateur devant : Windows cache ses touches à Nacre. Le 1er Tab ouvrait l'Alt+Tab de Windows, puis Nacre (qui revoit
  les touches dès que l'Alt+Tab de Windows est devant) ouvrait le sien par-dessous. Nacre laisse donc faire Windows si Alt a été
  pressé sans qu'il le voie, si la fenêtre devant est administrateur, ou si l'Alt+Tab de Windows est déjà ouvert.
- Essai par script : copie de debug avec `NACRE_TEST_TOUCHES=1` (accepte les touches simulées, ignorées sinon).

### Bureaux virtuels (`Services/VirtualDesktops.cs`, `Views/DesktopSlide.cs`)
- Les fenêtres « outils » de Nacre sont sur tous les bureaux ; les autres (Paramètres…) restent sur le bureau où elles ont été ouvertes.
- La fenêtre du glissement est exclue des captures pendant les deux photos (sinon la 2e photo la contiendrait) : un outil de capture
  d'écran ne la voit qu'une fois le glissement commencé. Ne pas en conclure qu'il n'y a pas d'animation : regarder `NACRE_TEST_BUREAUX`.
- Après un changement de bureau, Windows donne la main à une fenêtre du nouveau : la vue d'ensemble ignore cette perte de main un instant
  (`_holdUntil`) puis la reprend.

### Rangement et habillage (`Services/WindowSnap.cs`, `Services/WindowFrames.cs`)
- `SPI_SETWINARRANGING` (accrochage de Windows) prend sa valeur dans **uiParam** ; avec pvParam, il ne se rallume pas. Jamais avec
  `SPIF_UPDATEINIFILE` : rien n'est enregistré dans le profil.
- Tout ce qui est changé dans Windows est noté dans `%APPDATA%\Nacre\a-remettre.json` (`Recovery`) et remis au lancement suivant
  si Nacre a planté. Essai : arrêter de force la copie de debug, vérifier le fichier, relancer.
- Le calque des zones est posé juste derrière la fenêtre rangée (pas « toujours devant ») : sinon il voile la fenêtre qu'on glisse.
- Jamais `AllowsTransparency` sur une fenêtre de tout l'écran : dessinée sans la carte graphique (2 s de processeur pour 6 glisser).
  Prendre `MakeSeeThrough`. Sans `AllowsTransparency`, WPF retire `WS_EX_LAYERED` : pour laisser passer les clics, réduire la
  fenêtre avec `SetWindowRgn` (cadre de l'éclair de Windows + flèches).

### Animations des fenêtres (`Services/WindowAnimations.cs`)
- `DWMWA_CLOAK` est refusé sur les fenêtres des autres applis : pour les cacher pendant l'animation, `WS_EX_LAYERED` + opacité 0
  (leur vignette DWM reste visible). Ne pas toucher une fenêtre déjà « superposée » sans attributs lisibles (elle se dessine elle-même).
- L'animation d'ouverture de Windows doit être coupée **dès la création** de la fenêtre (`EVENT_OBJECT_CREATE`) : à l'affichage,
  c'est trop tard, les deux se superposent (image doublée, très visible en Rétro).
- Une fenêtre détruite n'a plus de vignette : la fermeture anime une photo prise au geste (croix, Alt+F4, croix de Nacre).
- Applis du Store (`ApplicationFrameWindow`) : encore voilées par Windows quand elles se montrent ou reviennent ; on attend
  `EVENT_OBJECT_UNCLOAKED`.
- Essai : copie de debug avec `NACRE_TEST_ANIMATIONS=<fichier>` (images, durée, plus grand trou pour chaque animation). Pour
  filmer, capturer une petite zone de l'écran en vraie taille : une capture de tout l'écran prend ~35 ms et mélange les images.

### Explorateur de fichiers (`Services/ExplorerTakeover.cs`, `Views/FilesWindow.cs`)
- Touche « Ordinateur » d'un clavier (touche programmable ou multimédia, `VK_LAUNCH_APP1` 0xB6) : Windows la marque **simulée** (drapeau
  0x10) alors qu'elle vient du clavier. `KeyHook` la laisse donc passer malgré ce drapeau.
- Windows garde une fenêtre d'Explorateur **prête d'avance**, invisible, et la montre sans la créer : `EVENT_OBJECT_CREATE` ne suffit
  pas. Il lui donne la main (`EVENT_SYSTEM_FOREGROUND`) ~10 ms avant de la montrer : c'est là qu'on la cache. Ne jamais la cacher
  d'avance : si Nacre plantait, le prochain dossier s'ouvrirait dans une fenêtre invisible.
- Miniatures de Windows : rangées tantôt de haut en bas, tantôt de bas en haut, avec la même annonce (`biHeight` > 0). Les lire par
  `GetDIBits` (`ShellIcons.Upright`), sinon elles sont à l'envers.
- Cadre de verre (`GlassFrameThickness = -1`) : les boutons de Windows se voient derrière les nôtres, d'où `WS_SYSMENU` retiré.
- Nos propres fenêtres se cachent par `DWMWA_CLOAK` (permis sur les nôtres), pas par `WS_EX_LAYERED` (WPF l'enlève).
- Glisser ou coller **vers** Nacre : toujours lire par `Incoming` (`Services/Incoming.cs`), jamais `DataFormats.FileDrop` seul. Un zip ouvert dans
  Windows, un téléphone ou un mail n'annoncent pas de `FileDrop` : ils étaient refusés. Essai : `NACRE_TEST_FICHIERS_DEPOTS=1` (vraie souris comprise).
- Dans un zip, `FileEntry.InZip` est vrai et le chemin (`x.zip\dossier\a.txt`) n'existe pas sur le disque : passer par `Zips` avant de le
  donner à Windows, et `FileReader.Exists` au lieu de `Directory.Exists`. Noms de fichiers toujours filtrés par `Zips.SafePath`.
- Essais : toujours dans un dossier créé pour ça, jamais sur les fichiers de l'utilisateur. Copie de debug : `NACRE_TEST_FICHIERS` (voir
  `Services/FilesTest.cs`) essaie tri, zip et luminosité et photographie la fenêtre seule.

### Luminosité (`Services/Brightness.cs`)
- Aucune autre appli n'est nécessaire (Twinkle Tray compris). Un écran peut ne pas répondre au démarrage ou au réveil : ne jamais conclure
  pour toujours qu'il ne se règle pas (`RetryMs`, `ScreensChanged`).

### Menus clic droit (`Views/Menus.cs`, `Native/ShellMenuHost.cs`)
- La touche Menu s'écoute **au relâchement** : ouvert à l'appui, le menu était refermé par WPF dès qu'on relâchait la touche.
- Les extensions des autres applis ne sont jamais chargées dans Nacre, seulement dans `Nacre.exe --menu-windows`. Deux `Nacre.exe` dans le
  Gestionnaire des tâches pendant qu'un menu est ouvert : normal.
- Pas de `DropShadowEffect` sur le menu lui-même : son texte devient flou. L'ombre est un cadre à part, derrière.

### Tests à l'écran
- Les captures de l'outil de contrôle de l'ordinateur masquent par un rectangle gris les fenêtres non
  autorisées, même transparentes : pour vérifier qu'une fenêtre est invisible, utiliser plutôt une petite
  appli de test qui capture l'écran (`CopyFromScreen`) et compare les images.
- Le fond d'écran animé (Wallpaper Engine) fausse les comparaisons d'images : vérifier à l'œil les cas douteux.
- Le dock se cache tout seul : amener la souris tout en bas de l'écran pour le faire sortir avant de cliquer.
- Si un clic échoue avec « le pointeur n'est pas où Claude l'a mis », l'utilisateur bouge sans doute la
  souris : arrêter les clics et tester autrement (par exemple appeler le code de Nacre.dll par réflexion).
- Le build échoue si la copie de debug tourne encore : la fermer avec `--quitter` d'abord.
- Une seule instance : si une copie de debug tourne encore, la nouvelle se ferme sans rien dire et le test regarde
  l'ancienne. Vérifier qu'aucun Nacre ne tourne avant chaque lancement.
- Écrire un `settings.json` de test avec PowerShell : les booléens doivent être de vrais booléens (une chaîne « false »
  empêche la lecture des réglages). `--vitrine` réenregistre `settings.json` : le remettre après.
- Animation : une rafale de captures d'une petite zone (une image toutes les ~6 ms) et le nombre d'images qui changent
  suffisent à voir un rebond (« Aucune » : quelques changements nets ; « Normales » : des dizaines).
- Musique de test sans ouvrir d'appli : `Windows.Media.Playback.MediaPlayer` (WinRT) dans un PowerShell caché, sur un
  WAV silencieux. Ouvrir un `.wav` avec `Start-Process` peut afficher « Ouvrir avec » : ne rien y choisir.
- Les applis ouvertes de l'utilisateur apparaissent dans les captures (titres, conversations) : ne garder dans le dépôt
  que des recadrages vérifiés.

- **Deux dossiers de réglages** : ce que Claude lit et écrit dans `%APPDATA%\Nacre` et `%LOCALAPPDATA%\Nacre` est une copie privée de l'appli
  Claude (`Packages\Claude_…\LocalCache`). Un Nacre lancé par Claude s'en sert aussi ; celui lancé par `schtasks` utilise les vrais. Pour
  regarder les vrais (jamais la clé Steam) : un petit script lancé dans le panneau Terminal (`run_in_terminal`).
- Mise à jour automatique : le plus sûr est de remettre l'ancienne version à sa place, de la lancer par `schtasks` et d'attendre 2 minutes.
  Avec `NACRE_VERSION_TEST` sur une copie qui remplace la version installée, la nouvelle hérite de la variable et se réinstalle en boucle.

### Outils
- Perl sur des fichiers en CRLF : utiliser `\r?\n` ; choisir un délimiteur comme `q|…|` quand le code
  contient `~` ou des accolades.
- L'avertissement git « LF will be replaced by CRLF » est sans gravité.
