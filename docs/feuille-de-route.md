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

## Tâches, dans l'ordre

| N° | Tâche | Contenu | État |
|---|---|---|---|
| 1 | **La base : ambiances et animations** | Ambiances complètes (elles prolongent les styles existants), animations communes, détection « jeu en cours », emplacement des options avancées dans les Paramètres | En cours |
| 2 | **Alt+Tab et vue d'ensemble** | Sélecteur de fenêtres avec aperçus en direct, vue de toutes les fenêtres ouvertes | À faire |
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

## Limites à garder en tête

- L'écran de verrouillage avec mot de passe, les demandes d'autorisation administrateur et Ctrl+Alt+Suppr restent ceux
  de Windows. Nacre ne cherche pas à les remplacer.
- Les barres de titre et les boutons des autres applis leur appartiennent.
- Les fenêtres lancées en administrateur peuvent refuser d'être déplacées ou habillées par Nacre : prévoir ce cas.
- Les fonctions de Windows non documentées (bureaux virtuels notamment) changent selon les versions : les isoler dans
  un fichier à part et revenir au comportement de Windows si elles manquent.
