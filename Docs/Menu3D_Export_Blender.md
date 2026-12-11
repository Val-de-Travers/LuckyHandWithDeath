# Menu 3D — export Blender → Unity

Le menu principal devient une scène 3D composée dans Blender (caméra, lampes, décor, 4 planes
« marque-pages » cliquables, main squelette animée). Ce document décrit l'export côté Blender et
l'installation côté Unity (menu `Tools/Menu 3D`).

## 1. Préparer la scène dans Blender

- **Les 4 planes cliquables** s'appellent `btn1` à `btn4`, dans l'ordre du menu :
  `btn1` Tutoriel · `btn2` Nouvelle partie · `btn3` Options · `btn4` Quitter.
  (D'autres mots-clés sont acceptés si tu les renommes : `tuto`, `nouvelle`/`partie`/`play`,
  `option`, `quit`.) Un seul objet par action.
- **Appliquer les transformations** sur les meshes statiques : `Ctrl+A → All Transforms`
  (sauf sur les objets animés / rigés, dont on garde l'origine).
- **Matériaux** : seul ce que le FBX transporte arrive dans Unity, c'est-à-dire la couleur de base,
  la métallicité / rugosité (valeurs), et les **textures image** branchées sur le Principled BSDF.
  Les nœuds procéduraux (Noise, ColorRamp, Mix…) ne passent pas : les baker en images
  (`Bake → Diffuse / Roughness / Normal`) et les rebrancher dans un Principled simple avant l'export.
- **Lampes** : Point, Spot et Sun passent ; les Area lights sont converties en Spot larges par
  l'outil (URP ne les rend pas en temps réel). Les watts sont convertis automatiquement (section 4).
- **Caméra** : sa focale, son capteur et son near/far sont repris tels quels. Le cadrage sera identique
  à Blender pour le même ratio d'image (mettre la Game view Unity en `16:9` si la scène Blender rend
  en 1920×1080).
- **Main squelette** : une action par animation (Idle, Survol, Clic…), toutes gardées dans le
  fichier (`Fake User` ou pistes NLA) pour qu'elles soient exportées.

## 2. Exporter en FBX

`File → Export → FBX (.fbx)`, destination : `Assets/Models/Menu/MenuScene.fbx`
(créer le dossier ; exporter **directement dans le projet** pour que les textures soient copiées à
côté du fichier).

| Section     | Réglage                                                                                  |
|-------------|------------------------------------------------------------------------------------------|
| Include     | Limit to : *Visible Objects* (ou *Selected* si tu sélectionnes tout ce qui doit partir)  |
|             | Object Types : **Empty, Camera, Lamp, Armature, Mesh**                                   |
| Transform   | Scale `1.00` · Apply Scalings : **FBX Units Scale** · Forward **-Z** · Up **Y**          |
|             | **Apply Unit ✓** · Use Space Transform ✓ · **Apply Transform ✗** (l'import Unity s'en charge) |
| Geometry    | **Apply Modifiers ✓** · Smoothing : **Face** · Triangulate Faces ✓                        |
| Armature    | Only Deform Bones ✓ · **Add Leaf Bones ✗** · Primary Y · Secondary X                      |
| Bake Animation | ✓ · **All Actions ✓** (ou NLA Strips selon ton organisation) · Simplify `0`           |
| Path Mode   | **Copy** · Embed Textures ✓ ou ✗ — les deux marchent, l'étape 1b extrait les images embarquées |

## 3. Installer dans Unity (menu `Tools/Menu 3D`)

1. Sélectionner `MenuScene.fbx` dans le Project → **1. Régler l'import du FBX sélectionné**.
   Active l'import de la caméra et des lampes, la conversion d'axes (plus de rotation −89.98°), les
   matériaux URP, les animations.
1b. **1b. Extraire textures + matériaux (Metallic-Smoothness)** : lit le FBX lui-même (format
   binaire) pour sortir les images embarquées dans `Textures/` et retrouver, par le graphe de
   connexions, les textures de chaque matériau (base, normale, roughness, metallic, émission) ; extrait
   les matériaux dans `Materials/`, règle les normal maps / cartes de données, et fabrique par matériau
   une carte `*_MetallicSmoothness.png` (R = metallic, A = 1 − roughness) que l'importeur URP ne sait
   pas produire. Sans cette étape, tout paraît gris ou plastique.
2. **2. Créer la scène MainMenu3D** : copie `MainMenu.unity` (MenuUI, panneau Options, EventSystem)
   en `MainMenu3D.unity`, l'ouvre et l'ajoute aux Build Settings.
3. **3. Installer le décor dans la scène ouverte** :
   - instancie le FBX sous `MenuDecor3D` ;
   - crée `Main Camera 3D` sous le nœud caméra Blender (ré-exporter avec une caméra déplacée met
     donc Unity à jour), renderer 3D, post-process activé, SMAA, HDR ;
   - désactive l'ancienne caméra orthographique 2D ;
   - `BoxCollider` + `MenuBookmark` sur les 4 planes reconnues (les manquantes sont listées) ;
   - `Menu3D` (`Menu3DController`) : rayon souris → survol / clic → `MenuUI` ;
   - `Menu3D Post-Process` (Volume global) avec le profil `Assets/Settings/Menu3D_PostProcess.asset` ;
   - masque `Background`, `MenuButtons` et `TitleMenu` du Canvas 2D — le panneau Options reste.
   - convertit les lampes Blender (watts) en intensités Unity et les range dans `Menu3DLighting`
     (sur `MenuDecor3D`) : un seul curseur **Exposure EV** règle toute la scène, comme l'exposition
     Blender. Les Area lights deviennent des Spots larges (URP ne les rend pas en temps réel).
4. **4. Vérifier et réparer** : à lancer si les boutons ne réagissent pas. Recrée le contrôleur
   `Menu3D` et le Volume s'ils manquent, pose/recale colliders et `MenuBookmark` sur `btn1..btn4`,
   signale les `MenuBookmark` orphelins (sans mesh) et tire un rayon de la caméra vers chaque bouton
   pour dire s'il est touché, masqué par un autre collider, ou hors champ.
   Pose aussi les libellés (voir ci-dessous).
4b. **5. Recréer les libellés des boutons** : chaque `btn` reçoit un enfant `Label` (TextMeshPro 3D,
   police IM Fell DW Pica comme le menu 2D) couché sur la plane, tourné vers la caméra, lisible de
   gauche à droite. Le texte vient de `Label Text` sur le `MenuBookmark` (Tutoriel, Nouvelle partie,
   Options, Quitter — modifiable, et traduisible plus tard) ; `Label Color` / `Label Hover Color`
   règlent la couleur au repos et au survol. Police et couleur d'un libellé existant sont conservées
   par l'étape 4 ; l'étape 5 repart de zéro.
4c. **7. Poser le rendu 3D en fond de l'interface 2D** (aussi fait par les étapes 3 et 4) — même recette
   que le portrait adverse : `Main Camera 3D` filme dans une RenderTexture (HDR, taille écran, recréée à
   chaque changement de résolution par `Menu3DSceneCamera`) affichée dans la RawImage `Scene3D`, premier
   enfant du Canvas. L'interface se compose dans son espace 2D habituel par-dessus. Une caméra UI
   orthographique (`Menu UI Camera` + `Menu3DUiCamera`) dessine le Canvas — cadrée sur son rect, 1 unité =
   1 pixel, au même endroit qu'en Overlay — et applique tonemapping + compositing à l'ensemble. La caméra 3D
   ne rend que son masque de libellés (calque `MenuText`), lu par la caméra UI ; le sous-canvas `UI_Couleur`
   (calque `MenuTextUI`) reçoit les éléments 2D qui doivent garder leur couleur. Garder la Game view
   visible : c'est son rendu qui alimente la RenderTexture vue dans la Scene view.
5. Play : survoler un marque-page le soulève et l'éclaircit, cliquer déclenche l'action. En cas de
   doute, cocher `Debug Log` sur `Menu3D` : la console dit ce que le rayon touche à chaque clic.
6. Quand le résultat convient : **Faire de MainMenu3D la scène de démarrage**.

Réglages fins ensuite dans l'Inspector : `MenuBookmark` (soulèvement, échelle, teinte, sons,
événements pour la main), `Menu3DController` (parallaxe caméra, calques), lampes (Intensity / Range /
ombres), Volume (post-process).

## 4. Lumières : Blender → Unity

Blender exporte la puissance (W) ×100, Unity divise par 100 : l'intensité importée vaut les watts
Blender, soit ~40× trop fort. L'outil applique :

| Lampe Blender | Intensité Unity        | Exemple                |
|---------------|------------------------|------------------------|
| Point / Spot  | W / (4π²) ≈ W / 39.5   | 33.9 W → 0.86, 5 W → 0.13 |
| Sun           | (W/m²) / π             | 3 W/m² → 0.95          |
| Area → Spot   | W / π² ≈ W / 9.9       | 10 W → 1.0             |

Ensuite, deux réglages à l'œil :
- **Exposure EV** sur `Menu3DLighting` (toutes les lampes ensemble, rapports conservés) ;
- **Base Intensity** d'une lampe dans la liste pour la retoucher seule.

Conseils pour une scène de table à la bougie :
- une seule lampe forte (key) avec ombres douces, les autres en remplissage 5–10× plus faibles ;
- la bougie : Point chaud (`FFB070`), portée 1–2 m, intensité 0.1–0.3 ; l'objet « flame » en matériau
  émissif ;
- `Range` ≥ distance à l'objet le plus loin, sinon la lumière s'éteint net ;
- ambiance (Lighting → Environment) très sombre : c'est le cas par défaut posé par l'outil.

## 5. Compositing Blender → post-process URP

### La chaîne du menu (RGB to BW → Bright/Contrast → Dithering → Chromatic Aberration)

Ni Blender (groupes de nœuds) ni URP n'ont ces effets en natif : ils sont reproduits par un effet plein
écran maison, exécuté **après** le post-process URP (comme le compositeur vient après le rendu) :

- `Assets/Shaders/BlenderCompositing.shader` — luminance Rec.709, formule exacte du nœud
  Bright/Contrast, pixelisation par blocs, quantification à N niveaux tramée par une matrice de Bayer
  8×8, décalage R/B directionnel ;
- `BlenderCompositing` (override de Volume, menu *LHWD/Compositing Blender (menu)*) — les valeurs des
  nœuds, dans leurs unités : Grayscale, Brightness/Contrast, Dither Intensity, Pixelate, Color Amount,
  Chromatic Offset (pixels) / Angle ;
- `BlenderCompositingFeature` (Renderer Feature) — inerte tant qu'aucun Volume n'a `Enabled` coché :
  les caméras du jeu, du portrait ou des dés ne sont pas touchées.

**`Tools/Menu 3D/6. Installer le compositing`** ajoute la feature au(x) renderer(s) 3D de l'asset URP et
l'override, activé avec les valeurs Blender (N&B, 0 / 1, 0.476 / 2 px / 17, offset 0.9 horizontal), dans
le profil du menu. Tout se règle ensuite dans le Volume `Menu3D Post-Process`.

**Couleur conservée dans le N&B** (section *1b* de l'override) : par défaut, seuls les objets du calque
`MenuText` — créé par l'étape 6, où sont placés les libellés — gardent leur couleur (la feature les
dessine dans un masque avant le post-process, avec la profondeur de la scène pour qu'un objet devant le
texte le cache). Le texte garde donc la couleur donnée par `Label Color` / `Label Hover Color` du
`MenuBookmark` (E34C4C pour le rouge). `Keep Source` permet aussi *Hue Everywhere* (tout ce qui a la
teinte de référence, décor compris) ou *Text Layer And Hue*.

### Dans la scène de jeu

**`Tools/Menu 3D/8. Installer le post-process du jeu dans la scène ouverte`** (SampleScene, TutoScene…)
pose un Volume global `Game Post-Process` avec son **propre profil** `Game_PostProcess.asset`, indépendant
de celui du menu, transforme la caméra principale en caméra UI (`Menu3DUiCamera`, post-process activé) et
passe le Canvas en *Screen Space – Camera* au même endroit qu'en Overlay. Les caméras des dés et du
portrait (post-process désactivé) ne sont pas compositées. Le `TutorialCanvas` créé à l'exécution reste en
Overlay, donc hors post-process. Un sous-canvas `UI_Couleur` reçoit les éléments à garder en couleur.

Valeurs de référence (réappliquées par les étapes 6 et 8 sur demande) :

| Réglage                | Menu 3D (`Menu3D_PostProcess`) | Jeu (`Game_PostProcess`)              |
|------------------------|--------------------------------|---------------------------------------|
| Tonemapping            | Neutral                        | aucun                                 |
| Couleurs épargnées     | rouge E34C4C, libellés + `UI_Couleur` seulement | E34C4C, D9B83E, 4C90E3, 4CE377 partout + `UI_Couleur` |
| Bright / Contrast      | 0 / 7                          | 0.3 / 0                               |
| Aberration chromatique | 0.9 px                         | 0.3 px                                |
| Dithering              | Bayer 8×8, 0.476, 2 px filtré, 17 couleurs (identique) |                       |

### Autres nœuds

Le Volume contient déjà ces overrides (désactivés sauf le tonemapping) ; il suffit de les cocher
et de reporter les valeurs :

| Nœud du compositeur Blender            | Override URP (Volume)                                   |
|----------------------------------------|---------------------------------------------------------|
| Glare (Bloom / Fog Glow)               | **Bloom** (Threshold, Intensity, Scatter)               |
| Glare (Streaks / Ghosts)               | Bloom + Lens Flare (approximation)                      |
| Lens Distortion (Distort / Dispersion) | **Lens Distortion** / **Chromatic Aberration**          |
| Color Balance / Hue Saturation / Bright-Contrast / Exposure | **Color Adjustments**, **Shadows Midtones Highlights**, **Lift Gamma Gain** |
| RGB Curves                             | **Color Curves**                                        |
| Vignette (masque elliptique + Mix)     | **Vignette**                                            |
| Grain (Noise + Mix)                    | **Film Grain**                                          |
| Defocus / Bokeh Blur                   | **Depth of Field** (Bokeh)                              |
| View Transform Filmic / AgX            | **Tonemapping** : Neutral (proche) ou ACES (plus contrasté) |
| Look (Color Management)                | Tonemapping + Color Adjustments (Contrast / Saturation) |
| Sun Beams                              | Pas d'équivalent direct (faux rayons : quads additifs)  |
| Pixelate / Posterize / Kuwahara        | Pas d'équivalent intégré (shader custom / Renderer Feature) |

Le rendu URP est en linéaire + HDR comme Blender : les valeurs de couleur se reportent à l'identique,
seules les intensités (bloom, lampes) demandent un ajustement à l'œil.
