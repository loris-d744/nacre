# Onglet « Fond d'écran » — conception validée le 24/12/2026

**But** : choisir facilement un beau fond, net sur tous les écrans, et donner à Nacre un premier démarrage spectaculaire.

## Ce qui est voulu
- Un onglet « Fond d'écran » dans les paramètres : grand aperçu, vignettes par genre (Nacre, Nature, Villes, Espace, Abstrait,
  Ultra-large). Un clic applique. Les images adaptées à la forme de l'écran passent en premier.
- « Fond de l'ambiance », « Fond d'écran Windows », « Image perso » et « Garder mon fond d'écran » y sont réunis (retirés de Bureau et Ambiances).
- 40 photos incluses dans Nacre : environ 28 grandes (3840 de large) et 12 panoramas (5120 si possible), belles en 16:9, 16:10, 21:9, 32:9.
- Un fond « Nacre » calculé en 3D (noir, peinture en relief, reflets nacrés), 7680 de large visé. L'utilisateur choisit parmi des essais.
- Changer d'ambiance remet le fond de l'ambiance, sauf si « Garder mon fond d'écran » est allumé.
- Nouvelle installation : fond « Nacre » dès le démarrage. Mise à jour : chacun garde son fond ; les nouveautés proposent le nouveau.
- Fonds affichés à la vraie taille de l'écran (avant : 1920 de large).

## Limites
- Le fond de Windows et Wallpaper Engine ne sont jamais modifiés.
- Licences permettant la redistribution, origine de chaque image dans `ORIGINES.md`. Ni marque, ni personne reconnaissable.
- Pas de téléchargement par Nacre, pas de diaporama. *(changé le 24/12 : voir `2026-12-24-fonds-en-ligne-design.md`)*
- Téléchargement de Nacre : environ 140 Mo.

## Approches étudiées
- Images incluses (**choisie**) : marche sans internet, mais plus lourd. Téléchargées au clic : léger, mais internet obligatoire.
- Une grande image recadrée + panoramas (**choisie**). Une version par format : meilleur cadrage, 2 à 3 fois plus lourd.
