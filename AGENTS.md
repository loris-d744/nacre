# Nacre — règles communes aux assistants

Nacre est un bureau personnalisé pour Windows 11 (WPF, .NET 8). Plusieurs assistants y travaillent, chacun son domaine.

| Assistant | Domaine | Branche | Dossier sur le PC |
|---|---|---|---|
| **Claude** | La mécanique : tout le code, les versions publiées | `v1-bureau` | `mon-bureau` |
| **Gemini** | Les thèmes (« ambiances ») et leurs fonds d'écran | `themes` | `mon-bureau-themes` |

À lire avant de commencer : `CLAUDE.md` (structure, essais, pièges déjà rencontrés) et, pour les thèmes, **`docs/guide-themes.md`**.

## Règles

1. **Répondre à l'utilisateur en français**, avec des mots simples : il n'est pas développeur.
2. **Le dépôt est public** : jamais de clé, de mot de passe, d'adresse e-mail, de nom ni de chemin personnel dans le code, les images,
   les commits ou les textes. Ne pas ouvrir `settings.json` dans `%APPDATA%\Nacre` : il contient une clé privée.
3. **Chacun sa branche et son dossier.** Ne jamais pousser sur la branche de l'autre, ni réécrire l'historique (`--force`).
4. **Au début de chaque séance**, récupérer le travail de l'autre. Pour Gemini, dans `mon-bureau-themes` :
   `git pull` puis `git fetch origin` puis `git merge origin/v1-bureau`.
5. **À la fin** : construction sans erreur, `--tests` sans `FAIL`, un commit clair en français, puis `git push`.
   L'utilisateur reste l'auteur du commit (déjà réglé, ne pas utiliser `--author`) ; l'assistant s'ajoute en dernière ligne (`Co-Authored-By`).
6. **Les thèmes rejoignent Nacre par une demande de fusion** (*pull request*) de `themes` vers `v1-bureau`, une fois validés par
   l'utilisateur. Claude la relit, la teste et la fusionne.
7. **Seul Claude publie une version**, et seulement si l'utilisateur le demande.
8. Une seule copie de Nacre tourne à la fois sur le PC : ne pas lancer d'essai à l'écran pendant que l'autre en fait un.
