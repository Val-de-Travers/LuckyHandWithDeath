# Optimisation graphique et réglage « Graphismes »

Note prise en octobre 2026, à la suite des ralentissements constatés sur la version web d'itch.io,
nettement plus marqués en plein écran.

## 1. Pourquoi ça ralentissait

Le jeu n'est pas limité par la géométrie — il n'y a presque aucun triangle à l'écran — mais par le
**remplissage** : le nombre de pixels à traiter. D'où un coût qui suit la surface de la fenêtre, et
donc un ralenti qui empire en plein écran. Les postes trouvés, du plus coûteux au plus discret :

| # | Poste | Constat |
|---|-------|---------|
| 1 | `BlenderCompositing.shader` | Le fragment appelait `Composite()` **trois fois** par pixel (une fois au centre, une fois par canal décalé pour l'aberration chromatique). Chaque appel fait 4 prélèvements de pixelisation, 1 à 2 prélèvements de masque, une conversion RVB→TSV, une boucle sur 6 teintes et un tramage de Bayer. En 1080p, c'est de loin le premier poste du jeu. |
| 2 | Tableau `BAYER8[64]` | Indexé par une valeur **variable**. Les compilateurs GLSL ES (donc WebGL) ne peuvent pas le garder en registres : ils le traduisent en cascade de comparaisons ou le rangent en mémoire. |
| 3 | Caméras des dés | Une caméra + une RenderTexture 512×512 en MSAA 4× **par dé**, jamais éteintes : cinq rendus complets par frame, même avec les dés parfaitement immobiles. |
| 4 | `Renderer3D_Portrait` | `Intermediate Texture : Always` imposait une texture intermédiaire plein écran **à chaque caméra 3D** (5 dés + portrait + décor du menu), alors qu'aucune d'elles ne fait de post-process. |
| 5 | Atlas d'ombres | 2048² pour la lumière principale, **4096² pour les lumières d'appoint** — une soixantaine de mégaoctets de textures de profondeur, pour des lampes dont la principale (le portrait) ne projette même pas d'ombre. |
| 6 | Divers URP | Résolution de cookies à 2048² (aucun cookie utilisé), lens flares (data-driven et screen-space) activés sans être utilisés. |

Vérifié et **écarté** (aucune modification) : le MSAA de l'écran était déjà coupé, le
`DefaultVolumeProfile` est à des valeurs neutres (bloom à 0, grain à 0), l'étalonnage est en LDR,
le SRP Batcher est actif, tous les sprites sont à 100 pixels par unité.

## 2. Première optimisation — sans changer l'image

Ces corrections donnent **exactement la même image** qu'avant.

### `Assets/Shaders/BlenderCompositing.shader`

`Composite()` ne dépendait de la position qu'à travers son **bloc de pixelisation** :

```hlsl
float2 block = floor(uv * _TexSize / _Pixelate);
```

Tout le reste — couleur prélevée, masques, teintes conservées, Bright/Contrast, cellule de Bayer —
se déduit de `block` seul. La fonction est donc **constante sur la surface d'un bloc**. Renommée
`CompositeBlock(block)`, elle n'est plus recalculée pour les canaux décalés que lorsque le décalage
franchit une frontière de bloc. Le résultat est identique **au bit près** ; seul le nombre d'appels
change :

| Scène | Pixelisation | Décalage | Appels avant | Appels après |
|-------|--------------|----------|--------------|--------------|
| En jeu | 2 px | 0,3 px | 3,0 | ≈ 1,3 |
| Menu   | 2 px | 0,9 px | 3,0 | ≈ 1,9 |

La matrice de Bayer est par ailleurs **calculée** au lieu d'être tabulée (entrelacement des bits de
`x^y` et `y`). Les 64 valeurs de l'ancien tableau sont reproduites à l'identique — vérifié
exhaustivement — en une douzaine d'opérations entières, sans accès mémoire.

### `Assets/Scripts/Dice3D/Dice3DRenderer.cs` — rendu à la demande

Une RenderTexture **conserve son contenu** quand la caméra qui la remplit est éteinte. La caméra de
chaque dé n'est donc rallumée qu'une frame, quand l'image à produire a réellement changé :
rotation ou écrasement du cube, cadrage, éclairage, couleurs, vignette repeinte, texture perdue,
dé qui réapparaît. C'est le principe déjà utilisé par la caméra du portrait adverse.

Dés posés (le cas le plus fréquent d'une partie) : **5 rendus complets par frame → 0**.

### `Assets/Settings/Renderer3D_Portrait.asset`

`Intermediate Texture : Always → Auto`. Vérifié dans la source d'URP 17.5
(`UniversalRendererRenderGraph.RequiresIntermediateAttachments`) : le drapeau `requiresIntermediateTexture`
que posent les passes du compositing est évalué **indépendamment** du mode `Always`. Les caméras qui
en ont besoin la gardent donc ; les sept autres ne la paient plus.

### `Assets/Settings/UniversalRP.asset`

| Réglage | Avant | Après |
|---------|-------|-------|
| Main Light Shadowmap | 2048 | 1024 |
| Additional Lights Shadowmap | 4096 | 1024 |
| Additional Lights Cookie | 2048 | 256 |
| Data-Driven Lens Flare | activé | coupé |
| Screen Space Lens Flare | activé | coupé |
| Adaptive Performance | activé | coupé |

## 3. Réglage « Graphismes » : Bas / Moyen / Élevé

`Assets/Scripts/GraphicsQuality.cs` — un seul interrupteur, enregistré dans `PlayerPrefs`
(`pref_graphics`), appliqué avant la première image (`RuntimeInitializeOnLoadMethod`) et à chaque
chargement de scène.

| | **Bas** | **Moyen** | **Élevé** |
|---|---|---|---|
| Échelle de rendu URP | 0,7 | 1,0 | 1,0 |
| HDR plein écran | coupé | tel quel | tel quel |
| Filtrage de la pixelisation | coupé (1 prélèvement au lieu de 4) | actif | actif |
| Aberration chromatique | coupée | coupée | active |
| Dés 3D | 256 px, sans MSAA | 384 px, MSAA 2× | 512 px, MSAA 4× |
| Portrait adverse | ×1, sans MSAA | ×1, MSAA 2× | ×2, MSAA 4× |
| Atlas d'ombres (principale / appoint) | 512 / 256 | 1024 / 512 | valeurs de l'asset |
| Distance d'ombres | 20 | 35 | valeur de l'asset |
| Filtrage anisotrope | coupé | actif | actif |

**Niveau par défaut : « Moyen » dans le navigateur, « Élevé » sur machine locale.**

« Moyen » garde l'**échelle de rendu pleine** et ne touche pas au HDR : la trame et la pixelisation
du compositing restent au pixel près celles du rendu de référence. Il ne retire que l'aberration
chromatique (0,3 px en jeu — invisible) et divise par deux le suréchantillonnage du portrait.

« Bas » change l'aspect, et c'est assumé : à 0,7 d'échelle, les blocs de pixelisation et la trame
de Bayer apparaissent plus gros, puisqu'ils sont calculés dans les pixels de la cible de rendu. Sans
HDR, les hautes lumières du décor 3D du menu peuvent aussi s'écrêter un peu plus tôt. C'est le
niveau des machines qui n'y arrivent pas autrement.

Le décor 3D du menu n'a **pas** de réglage propre dans ce tableau : l'échelle de rendu du pipeline
s'applique déjà à sa caméra (voir ci-dessous). L'échelle `Menu3DSceneCamera.renderScale` reste un
réglage d'auteur, posé dans la scène, et le niveau de détail n'y touche pas — les cumuler donnerait
0,7 × 0,6 = 0,42 de la résolution de l'écran.

### L'échelle de rendu s'applique aussi aux RenderTextures

Piège vérifié dans la source d'URP 17.5 (`UniversalRenderPipeline.InitializeAdditionalCameraData`) :
`renderScale` s'applique à **toute** caméra de jeu, y compris celles qui dessinent dans une
RenderTexture — seules les vues Scene, Preview et Reflection y échappent. Une telle caméra rend donc
en réduit, puis agrandit vers sa cible.

Conséquence : le masque des libellés 3D du menu (`Menu3D_KeepMask`) ne peut pas être alloué à la
taille de la texture couleur. C'est un **attachement** de la passe « Keep colour mask », à côté de la
profondeur de la scène, et le render graph refuse des attachements de dimensions différentes :

```
Exception: In pass 'Keep colour mask' … Mismatch in fragment dimensions
when using resource 'Menu3D_KeepMask'. Expected 806 x 453 x 1 but got 1152 x 648 x 1
```

(1152 × 648 = l'écran × l'échelle du décor ; 806 × 453 = ce même format × l'échelle de rendu 0,7 du
niveau « Bas ».) Le menu partait alors au noir.

`Menu3DSceneCamera.EnsureMask(width, height)` alloue donc le masque à une taille **imposée**, que
`BlenderCompositingFeature` lit dans `cameraData.cameraTargetDescriptor` — le descripteur porte déjà
la taille réduite, et c'est la seule source fiable : recalculer l'échelle à la main redupliquerait
les arrondis et les seuils d'URP. La différence de taille avec la texture couleur est sans
conséquence à la lecture, le compositing échantillonnant le masque en coordonnées normalisées.

### Intégrité de l'asset URP

Les réglages du pipeline sont modifiés **en mémoire**. Leurs valeurs d'origine sont relevées au
premier passage et remises à l'identique en quittant (`Application.quitting`, qui se déclenche aussi
en sortant du mode Play) : l'asset n'est jamais laissé modifié sur le disque.

### Interface

`MenuUI.SetupGraphicsDropdown()` ajoute la liste déroulante dans la section « Écran » du panneau
Options. Elle n'existe dans aucune scène : elle est **fabriquée par copie** d'une liste déjà en
place (celle du mode d'affichage en priorité), ce qui évite un câblage dans l'Inspector pour
`MainMenu` **et** `MainMenu3D`, et lui donne d'office la bonne police, les bonnes couleurs et le bon
gabarit d'options. Elle se place sous la dernière ligne **visible** de la section : dans le
navigateur, où « Écran » et « Résolution » sont masquées, elle prend naturellement leur place.

Le champ `graphicsDropdown` reste exposé dans l'Inspector : y assigner une liste déroulante nommée
`GraphicsDropdown` la fait utiliser telle quelle, sans copie.

## 4. Pistes non appliquées

- **`webGLExceptionSupport`** (Player Settings) est à « Explicitly Thrown Exceptions Only ». Le
  passer à « None » gagne un peu de temps processeur, mais fait disparaître toute information en cas
  de plantage. À décider au moment de publier, pas avant.
- **Découper le Canvas** : les 152 `Image` et 196 cibles de raycast du plateau vivent sur un seul
  Canvas, donc le moindre changement de texte en reconstruit tout le maillage. Séparer la partie
  statique (fond, cadres) de la partie qui change (scores, dés, journaux) supprimerait ces
  reconstructions. Chantier à part : il touche la hiérarchie des scènes.
