using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

// ================================ RÉGLAGE « GRAPHISMES » : BAS / MOYEN / ÉLEVÉ ================================
// Un seul interrupteur pour tout ce qui coûte cher à l'image, parce que le jeu est limité par le
// REMPLISSAGE (le nombre de pixels à traiter) et non par la géométrie : il n'y a presque pas de
// triangles à l'écran, mais chaque pixel traverse le compositing Blender, et sept caméras
// secondaires remplissent des RenderTextures. C'est pour ça que le ralenti empire en plein écran :
// le coût suit la surface de la fenêtre.
//
// Ce que chaque niveau change, du plus rentable au plus discret :
//   · l'échelle de rendu (URP renderScale) — un rendu à 70 % de la surface coûte deux fois moins ;
//   · le détail du compositing (BlenderCompositingFeature.qualityLevel) ;
//   · la résolution et l'anti-aliasing des dés 3D et du portrait adverse ;
//   · les ombres (taille des atlas et distance).
//
// L'échelle de rendu couvre à elle seule le décor 3D du menu : URP l'applique AUSSI aux caméras qui
// dessinent dans une RenderTexture, et pas seulement à celles qui vont à l'écran.
//
// « Moyen » garde l'échelle de rendu PLEINE et ne touche pas au HDR : la trame et la pixelisation du
// compositing restent donc exactement celles d'aujourd'hui. Seuls « Bas » change l'aspect, et c'est
// assumé — c'est le niveau des machines qui n'y arrivent pas autrement.
//
// Les réglages de l'asset URP sont relevés au premier passage et remis à l'identique en quittant :
// dans l'éditeur, les écrire laisserait sinon le fichier modifié après chaque Play.
// =============================================================================================================

public static class GraphicsQuality
{
    public const string PREF_KEY = "pref_graphics";

    public const int Low = 0;
    public const int Medium = 1;
    public const int High = 2;

    public static readonly string[] LabelsFr = { "Bas", "Moyen", "Élevé" };
    public static readonly string[] LabelsEn = { "Low", "Medium", "High" };

    /// <summary>Niveau par défaut : « Moyen » dans le navigateur, « Élevé » sur machine locale.</summary>
    public static int DefaultLevel =>
#if UNITY_WEBGL && !UNITY_EDITOR
        Medium;
#else
        High;
#endif

    static int s_level = -1;

    /// <summary>Niveau courant (0 bas, 1 moyen, 2 élevé). L'écrire applique et enregistre.</summary>
    public static int Level
    {
        get
        {
            if (s_level < 0) s_level = Mathf.Clamp(PlayerPrefs.GetInt(PREF_KEY, DefaultLevel), Low, High);
            return s_level;
        }
        set
        {
            int wanted = Mathf.Clamp(value, Low, High);
            if (s_level == wanted) return;
            s_level = wanted;
            PlayerPrefs.SetInt(PREF_KEY, wanted);
            PlayerPrefs.Save();
            Apply();
        }
    }

    // ---- Valeurs d'origine de l'asset URP, pour ne jamais les perdre ----
    struct PipelineDefaults
    {
        public float renderScale;
        public bool supportsHdr;
        public int mainLightShadowmapResolution;
        public int additionalLightsShadowmapResolution;
        public float shadowDistance;
    }

    static PipelineDefaults s_defaults;
    static bool s_defaultsRead;
    static bool s_hooked;

    // ------------------------------------------------------------------ DÉMARRAGE

    // Avant la première scène : le niveau doit être en place avant la première image, sinon la
    // première seconde de jeu est rendue avec les réglages de l'asset.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
        Hook();
        Apply();
    }

    static void Hook()
    {
        if (s_hooked) return;
        s_hooked = true;
        // Les dés, le portrait et le décor du menu sont des composants de scène : il faut les
        // retrouver à chaque chargement.
        SceneManager.sceneLoaded += (_, __) => ApplyToSceneComponents();
        Application.quitting += OnQuitting;
    }

    // En quittant (et, dans l'éditeur, en sortant du mode Play) l'asset URP retrouve ses valeurs :
    // sans ça, un passage par « Bas » laisserait le fichier modifié sur le disque.
    static void OnQuitting()
    {
        RestorePipelineDefaults();
        s_defaultsRead = false;   // relues à la session suivante, au cas où l'asset ait changé
    }

    // ------------------------------------------------------------------ APPLICATION

    /// <summary>Applique le niveau courant au pipeline et aux composants de la scène ouverte.</summary>
    public static void Apply()
    {
        Hook();
        ApplyToPipeline();
        ApplyToSceneComponents();
    }

    static void ApplyToPipeline()
    {
        int level = Level;

        // Le compositing plein écran : la passe la plus chère du jeu.
        BlenderCompositingFeature.qualityLevel = level;

        // Filtrage anisotrope : inutile sur des sprites vus de face, et payé sur chaque texture.
        QualitySettings.anisotropicFiltering =
            level == Low ? AnisotropicFiltering.Disable : AnisotropicFiltering.Enable;

        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp) return;

        if (!s_defaultsRead)
        {
            s_defaults = new PipelineDefaults
            {
                renderScale = urp.renderScale,
                supportsHdr = urp.supportsHDR,
                mainLightShadowmapResolution = urp.mainLightShadowmapResolution,
                additionalLightsShadowmapResolution = urp.additionalLightsShadowmapResolution,
                shadowDistance = urp.shadowDistance,
            };
            s_defaultsRead = true;
        }

        switch (level)
        {
            case Low:
                // 0.7 d'échelle = la moitié des pixels à traiter. C'est le seul réglage qui
                // divise le coût du compositing, qui domine tout le reste.
                urp.renderScale = 0.7f;
                // Le HDR double la largeur du tampon couleur plein écran. Il n'est utile qu'au
                // décor 3D du menu (hautes lumières avant tonemapping) : en « Bas », on l'échange
                // contre de la bande passante.
                urp.supportsHDR = false;
                urp.mainLightShadowmapResolution = 512;
                urp.additionalLightsShadowmapResolution = 256;
                urp.shadowDistance = 20f;
                break;

            case Medium:
                // Échelle et HDR laissés tels quels : la trame du compositing reste au pixel près
                // celle du rendu de référence.
                urp.renderScale = s_defaults.renderScale;
                urp.supportsHDR = s_defaults.supportsHdr;
                urp.mainLightShadowmapResolution = Mathf.Min(1024, s_defaults.mainLightShadowmapResolution);
                urp.additionalLightsShadowmapResolution = 512;
                urp.shadowDistance = Mathf.Min(35f, s_defaults.shadowDistance);
                break;

            default:
                RestorePipelineDefaults();
                break;
        }
    }

    static void RestorePipelineDefaults()
    {
        if (!s_defaultsRead) return;
        if (GraphicsSettings.currentRenderPipeline is not UniversalRenderPipelineAsset urp) return;

        urp.renderScale = s_defaults.renderScale;
        urp.supportsHDR = s_defaults.supportsHdr;
        urp.mainLightShadowmapResolution = s_defaults.mainLightShadowmapResolution;
        urp.additionalLightsShadowmapResolution = s_defaults.additionalLightsShadowmapResolution;
        urp.shadowDistance = s_defaults.shadowDistance;
    }

    static void ApplyToSceneComponents()
    {
        int level = Level;

        // Dés 3D : une caméra et une RenderTexture par dé. Diviser la résolution par deux divise
        // par quatre le nombre de pixels à remplir, cinq fois.
        var dice = Object.FindAnyObjectByType<Dice3DRenderer>(FindObjectsInactive.Include);
        if (dice)
        {
            int size = level == Low ? 256 : level == Medium ? 384 : 512;
            int samples = level == Low ? 1 : level == Medium ? 2 : 4;
            dice.ApplyRenderTargetSettings(size, samples);
        }

        // Portrait adverse : le suréchantillonnage double la résolution dans les deux sens, donc
        // quadruple la surface à rendre — pour un personnage affiché dans une vignette.
        var portrait = Object.FindAnyObjectByType<Portrait3DRenderer>(FindObjectsInactive.Include);
        if (portrait)
        {
            portrait.supersampling = level >= High ? 2 : 1;
            portrait.msaa = level == Low ? 1 : level == Medium ? 2 : 4;
        }

        // Le décor 3D du menu n'a RIEN à régler ici : l'échelle de rendu du pipeline s'applique
        // déjà aux caméras qui dessinent dans une RenderTexture (vérifié dans
        // UniversalRenderPipeline.InitializeAdditionalCameraData : seules les vues Scene, Preview
        // et Reflection y échappent). Y ajouter l'échelle propre de Menu3DSceneCamera multiplierait
        // les deux réductions — 0,7 × 0,6 = 0,42 de la résolution de l'écran, soit une bouillie.
    }
}
