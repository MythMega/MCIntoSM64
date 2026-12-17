# Alpha Layers 60 — projet de test en jeu

But : juger en jeu le revert `LAYER_ALPHA` (verre, feuilles) et l'occlusion des arbres.

## Contenu

| Fichier | Rôle |
| --- | --- |
| `alpha_layers60.sm64proj` | le projet (échelle **60**, alpha, collision, textures) |
| `alpha_layers60.schem` | copie de confort de la structure ; elle est incluse dans le projet |
| `make_schem.py` | régénère les deux fichiers ci-dessus (`python make_schem.py`) |
| `mod/alpha_layers_60/` | le mod exporté, **prêt à copier** dans `mods/` |

## Installer

Copier le dossier `mod/alpha_layers_60` dans le dossier `mods/` de SM64CoopDX, puis
démarrer sur une sauvegarde neuve (le mod démarre dans sa seule zone).
`/alpha_layers_60-warp glass_leaves_water` y retourne si besoin.

Depuis l'option B, la zone **remplace le jardin du château**
(`LEVEL_CASTLE_GROUNDS`) : le jeu démarre dedans, et la mort, `Exit level` et
`Exit to Castle` y reviennent par le pipeline du jeu de base. Le mod n'utilise
plus `level_register` ni `HOOK_BEFORE_WARP` ; le dossier exporté est
`levels/castle_grounds/`.

## Ce qu'il y a dans la zone

* une salle de verre (4 murs, toit) avec une porte, un sol d'herbe ;
* un mur de verre de 10 blocs (z = 12) devant **deux arbres** (`bhvTree`), posés 3 blocs
  plus loin (z = 9), l'un derrière l'autre depuis le spawn ;
* un arbre en blocs : tronc, feuilles sur 3 couches, une colonne de verre qui traverse
  la canopée ;
* une piscine d'eau de 3 blocs de profondeur, rebord de pierre 2 blocs au-dessus de
  l'herbe ;
* une pièce et un goomba dans la salle de verre.

Les deux arbres sont des modèles **mélangés** dessinés après le niveau. Leur geo
(`actors/tree/geo.inc.c`) ne pose aucun mode de rendu : elle hérite de celui de la
couche. C'est donc un vrai témoin du revert `LAYER_ALPHA`.

## Ce qu'il faut regarder

1. **Mur de verre + arbres** : les deux arbres sont derrière le verre. De la face
   avant, le verre doit les cacher ; en tournant, ils ne doivent pas apparaître à
   travers le verre quand ils sont derrière.
2. **Arbre proche / arbre loin** : le feuillage de l'arbre proche doit cacher celui de
   l'arbre du fond. Défaut à reconnaître : si le revert est faux, le feuillage proche
   n'écrit plus la profondeur et l'arbre du fond (ou l'eau) apparaît **à travers** ses
   feuilles.
3. **Feuilles** : la canopée ne doit pas laisser voir les faces du fond ; une feuille
   ne doit pas s'afficher devant une autre feuille plus proche.
4. **Colonne de verre dans les feuilles** : le verre doit être masqué par les feuilles
   qui sont devant lui, et inversement.
5. **Eau** : la piscine reste mélangée, elle ne devient pas un trou noir ; regarder
   l'eau **à travers le verre** et le verre **à travers l'eau**.
6. **Mort** : sauter sur le rebord, entrer dans l'eau et attendre au fond (3 blocs =
   180 unités, la tête est sous la surface). La noyade doit suivre le pipeline du
   jeu de base : `WARP_NODE(0xF1, LEVEL_CASTLE_GROUNDS, 1, 0x0A)` dans le script,
   une vie en moins, puis `init_mario()` au spawn. C'est le point de l'enquête
   `docs/10-death-and-levels.md` et de l'implémentation `docs/11-option-b.md`.

## Limites

* Aucun test en jeu n'a été fait ici : le fichier a été exporté et relu (couches
  `mesh_layer_2` / `mesh_layer_3`, les trois reverts, boîte d'eau), pas lancé.
* À l'échelle 60, la zone fait 1200 × 720 × 1200 unités.
* La zone est un `hub` (cours 0) : pas d'écran de sélection d'acte, pas d'étoile.
  Elle remplace le jardin du château, pas un cours ; `gLevelValues.entryLevel`
  vaut `LEVEL_CASTLE_GROUNDS`.
