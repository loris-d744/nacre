# Guide des thèmes (pour Gemini, et toute personne qui en crée)

Dans Nacre, un thème s'appelle une **ambiance** : couleurs, matière, arrondis, police, horloge, fond d'écran et mouvements changent
ensemble, d'un clic. La mécanique est prête ; ce guide dit comment en ajouter sans toucher au reste.

## Ce que veut l'utilisateur

- Plusieurs ambiances qui donnent chacune l'impression d'**un autre ordinateur**, avec leur propre fond d'écran.
- Une ambiance ne change **ni les sons, ni le dock ou la barre** (ce sont les « dispositions », à part).
- Il n'est pas développeur : lui parler **en français, avec des mots simples**. Lui poser ses questions à choix multiples avant de
  commencer, lui montrer des captures, et attendre son accord avant de passer à l'ambiance suivante.
- « Néon » a été retirée à sa demande : ne pas la remettre sans qu'il le demande. Les fonds existants restent (`neon` compris) :
  des styles déjà enregistrés s'en servent.

## Ajouter une ambiance : les 4 endroits

1. **`src/Nacre/Services/Styles.cs`**, liste `Ambiances` : une entrée, à la fin.

   ```csharp
   new()
   {
       Name = "Forêt", Scope = StyleScope.Look, Theme = new()
       {
           Accent = "#4FA56B", Surface = "glass", Blur = 40, Clarity = 0.6, Darkness = 0.15, ColorTint = 0.25, Rim = 0.7, Roundness = 1.1, Shadow = 0.5,
           UiFont = "Segoe UI", ClockFont = "Palatino Linotype", ClockWeight = "Normal", ClockSize = 160, ClockColor = "#F2F7EE",
           Backdrop = "foret", Motion = "soft",
       },
   },
   ```

2. **Le fond d'écran**, au choix :
   - **une image** : la poser dans `src/Nacre/Assets/Fonds/`, par exemple `foret.jpg`. Le nom du fichier est la valeur de `Backdrop`.
     Nom en minuscules, sans accent, sans espace ni point. Ajouter aussi la même image en petit (400 de haut) dans
     `Assets/Fonds/Vignettes/`, et une ligne dans le premier groupe de `src/Nacre/Services/Wallpapers.cs` (nom affiché, partie à garder
     sur un écran très large) : elle apparaît alors dans l'onglet « Fond d'écran » ;
   - **un dessin** : une fonction dans `src/Nacre/Services/Backdrops.cs` (modèles : `Aurora`, `Retro`), son nom dans `Ids` et dans le
     `switch` de `Draw`. Avantage : il suit la couleur choisie par l'utilisateur et ne pèse rien.
   - Fond clair : baisser le voile sombre du bureau dans `Backdrops.Shade` (1 = habituel, 0,3 pour Rétro et Nacre).
3. **`src/Nacre/Views/SettingsWindow.cs`** : la petite phrase de description, à côté de celle d'« Aurore ».
4. **`src/Nacre/Lang/en.json`, `zh.json`, `ru.json`** : le nom et la phrase, dans les **trois** fichiers (le texte français sert de clé).

## Les réglages

| Réglage | Valeurs | Ce que ça change |
|---|---|---|
| `Accent` | `#RRGGBB`, ou `windows` | Couleur du thème (boutons, sélection, contour des fenêtres) |
| `Surface` | `glass`, `gloss`, `solid`, `shaded` | Matière : verre, verre brillant façon 2007, uni, légèrement ombré |
| `Light` | vrai / faux | Thème clair : surfaces claires et textes noirs (modèle : Désert). Choisir une `ClockColor` foncée si le haut du fond est clair |
| `Blur` | 0 à 60 | Flou du verre |
| `Clarity` | 0 à 1 | Transparence du verre |
| `Darkness` | 0 à 0,6 | Teinte sombre sur le verre |
| `ColorTint` | 0 à 1 | Part de la couleur du thème dans le verre |
| `Rim`, `RimAccent` | 0 à 1, vrai / faux | Reflets et liseré ; liseré dans la couleur du thème |
| `Roundness` | 0,1 à 1,4 | Arrondi des coins (les fenêtres des autres applis suivent) |
| `Shadow` | 0 à 1 | Force des ombres |
| `UiFont`, `ClockFont` | police **livrée avec Windows 11** | Texte de Nacre, horloge |
| `ClockWeight`, `ClockSize`, `ClockColor` | `Thin` / `Light` / `Normal` / `Bold`, 60 à 260, couleur ou `accent` | Horloge du bureau |
| `Motion` | `bouncy`, `soft`, `sharp`, `stepped` | Caractère des mouvements |
| `Backdrop` | nom d'un fond, ou vide | Fond du bureau de Nacre (celui de Windows n'est jamais modifié) |

Ne pas mettre dans une ambiance les réglages des listes `NotStyle` et `LayoutProps` de `Styles.cs` : ils sont ignorés.

## Règles pour les images

- **Licence** : seulement des images générées pour Nacre, ou libres de droits pour un projet public sous licence MIT. Noter leur origine
  dans `src/Nacre/Assets/Fonds/ORIGINES.md` (nom, comment elle a été faite, licence). Pas de marque, de logo, de personnage connu, ni
  de fond d'écran de Windows, d'Apple ou d'un jeu.
- **Taille** : **au moins 3440 de large** (l'écran de l'utilisateur) et 1440 de haut, avec de vrais détails : une petite image agrandie
  est floue. En `.jpg`, **2 Mo au plus** : elle est rangée dans le programme.
- **Netteté** : regarder l'image en taille réelle (100 %) avant de la choisir. Une grande photo peut être floue ou granuleuse : partir de
  l'original (`?q=95&fm=jpg` sur Unsplash) et le réduire, jamais d'une petite version.
- **Cadrage** : l'image remplit l'écran, ce qui dépasse est coupé, le milieu reste. Elle doit marcher en 16:9 **et** en 21:9 : rien
  d'important près des bords.
- **Lisibilité** : l'heure s'affiche en haut au milieu, les widgets et le dock par-dessus. Prévoir des zones calmes, sans texte.
- Enlever les données cachées de l'image (lieu, appareil, auteur).

## Vérifier

```powershell
dotnet build src/Nacre -c Debug
```

Les tests (ils ne montrent aucune fenêtre) doivent finir par `TOTAL x/x`, sans aucun `FAIL` :

```powershell
src\Nacre\bin\Debug\net8.0-windows10.0.19041.0\Nacre.exe --tests tests.txt
```

Photos de l'ambiance, en dock et en barre (rien n'est enregistré ; `foret` = son fond). Il faut d'abord fermer le Nacre installé, et le
relancer à la fin : une seule copie tourne à la fois.

```powershell
& "$env:LOCALAPPDATA\Programs\Nacre\Nacre.exe" --quitter
src\Nacre\bin\Debug\net8.0-windows10.0.19041.0\Nacre.exe --ambiances captures-essai foret
schtasks /run /tn Nacre
```

À regarder : les chiffres de l'heure ne touchent pas la date (ceux de Georgia et de Constantia descendent sous la ligne : à éviter), le
texte reste lisible partout (volets, menus, fichiers, notifications), l'heure se détache du fond, le verre se distingue du
fond. Ne pas ajouter ces photos au dépôt : elles peuvent montrer des noms d'applis.

## Ce qu'il ne faut pas toucher

Tout le reste du code (fenêtres, clavier, fichiers, installation, mises à jour) est le domaine de Claude. S'il manque quelque chose à la
mécanique pour une idée de thème (nouvelle matière, fond animé, sons…), **ne pas la bricoler** : la décrire dans la section
« Demandes » ci-dessous, et l'utilisateur la confiera à Claude.

## Demandes à la mécanique

*(vide pour l'instant)*
