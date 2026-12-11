using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UI;

// ============================ CAMÉRA 3D DU MENU → RENDU PLAT DANS L'UI ============================
// Même recette que le portrait adverse : la caméra de la scène Blender ne dessine pas à l'écran, elle
// filme dans une RenderTexture de la taille de l'écran, affichée dans une RawImage plein écran posée
// au FOND du Canvas 2D. L'interface (logo, textes, Options) se compose donc dans son espace 2D habituel,
// par-dessus le rendu 3D, et c'est la caméra UI (Menu3DUiCamera) qui applique post-process et
// compositing à l'ensemble.
//
// Ce composant tient à jour :
//   · la RenderTexture couleur (HDR linéaire, sans post-process : le tonemapping vient après, sur l'UI) ;
//   · une RenderTexture « masque » où BlenderCompositingFeature dessine les libellés 3D, pour qu'ils
//     gardent leur couleur dans le N&B final (Menu3DSceneCamera.Current.MaskHandle) ;
//   · leur taille, recréée quand la résolution change (plein écran, fenêtré…).
// ExecuteAlways : le fond 3D est visible dans le Canvas sans lancer le jeu.
// ================================================================================================

[ExecuteAlways]
[RequireComponent(typeof(Camera))]
public class Menu3DSceneCamera : MonoBehaviour
{
    public static Menu3DSceneCamera Current { get; private set; }

    [Tooltip("RawImage plein écran, au fond du Canvas, qui affiche le rendu (« Scene3D »).")]
    public RawImage target;
    [Tooltip("Facteur d'échelle du rendu 3D par rapport à l'écran (1 = pleine résolution).")]
    [Range(0.25f, 1f)] public float renderScale = 1f;

    public Camera Camera { get; private set; }
    public RenderTexture ColorTexture { get; private set; }
    public RenderTexture MaskTexture { get; private set; }
    /// <summary>Handle RTHandle du masque, pour BlenderCompositingFeature (null tant que rien n'est alloué).</summary>
    public RTHandle MaskHandle { get; private set; }

    void OnEnable()
    {
        Camera = GetComponent<Camera>();
        Current = this;
        RenderPipelineManager.beginContextRendering += OnBeginContextRendering;
        EnsureTextures();
    }

    void OnDisable()
    {
        RenderPipelineManager.beginContextRendering -= OnBeginContextRendering;
        if (Current == this) Current = null;
        if (Camera && Camera.targetTexture == ColorTexture) Camera.targetTexture = null;
        if (target && target.texture == ColorTexture) target.texture = null;
        Release();
    }

    void Update()
    {
        // Garde la RawImage branchée si elle a été (ré)assignée dans l'Inspector.
        if (target && ColorTexture && target.texture != ColorTexture) target.texture = ColorTexture;
    }

    // Avant que le pipeline ne prépare les caméras de la frame : la cible doit déjà être à la bonne taille.
    void OnBeginContextRendering(ScriptableRenderContext ctx, List<Camera> cameras)
    {
        // Seulement quand NOTRE caméra est de la partie (rendu de la Game view) : pendant un repaint de
        // la Scene view, Screen.width/height désignent la Scene view et recréeraient les textures pour rien.
        if (Camera && cameras.Contains(Camera)) EnsureTextures();
    }

    /// <summary>(Re)crée la texture couleur à la taille de l'écran si besoin et la branche.</summary>
    public void EnsureTextures()
    {
        if (!Camera) Camera = GetComponent<Camera>();
        int w = Mathf.Max(8, Mathf.RoundToInt(Screen.width * renderScale));
        int h = Mathf.Max(8, Mathf.RoundToInt(Screen.height * renderScale));

        if (ColorTexture && (ColorTexture.width != w || ColorTexture.height != h)) ReleaseColor();

        if (!ColorTexture)
        {
            ColorTexture = new RenderTexture(w, h, 24, RenderTextureFormat.ARGBHalf)
            {
                name = "Menu3D_Color",
                hideFlags = HideFlags.DontSave,
                antiAliasing = 1,
            };
            ColorTexture.Create();
        }

        if (Camera.targetTexture != ColorTexture) Camera.targetTexture = ColorTexture;
        if (target && target.texture != ColorTexture) target.texture = ColorTexture;
    }

    /// <summary>
    /// (Re)crée le masque des libellés 3D à une taille IMPOSÉE et renvoie son handle.
    ///
    /// Le masque ne suit pas la taille de la texture couleur mais celle à laquelle URP rend
    /// RÉELLEMENT cette caméra : l'échelle de rendu du pipeline (réglage « Graphismes ») s'applique
    /// aussi aux caméras qui dessinent dans une RenderTexture — la caméra rend alors en réduit puis
    /// agrandit vers sa cible. Comme le masque est un ATTACHEMENT de la passe, à côté de la
    /// profondeur de la scène, la moindre différence de dimensions fait échouer le render graph
    /// (« Mismatch in fragment dimensions ») et le menu part au noir. L'appelant
    /// (BlenderCompositingFeature) lit donc la taille dans le descripteur de cible d'URP, seule
    /// source fiable, plutôt que de recalculer l'échelle de son côté.
    ///
    /// La différence de taille avec la couleur est sans conséquence à la lecture : le compositing
    /// échantillonne le masque en coordonnées normalisées, les deux couvrant la même surface d'écran.
    /// </summary>
    public RTHandle EnsureMask(int width, int height)
    {
        int w = Mathf.Max(8, width);
        int h = Mathf.Max(8, height);
        if (MaskTexture && (MaskTexture.width != w || MaskTexture.height != h)) ReleaseMask();

        if (!MaskTexture)
        {
            MaskTexture = new RenderTexture(w, h, 0, RenderTextureFormat.ARGB32)
            {
                name = "Menu3D_KeepMask",
                hideFlags = HideFlags.DontSave,
                antiAliasing = 1,
            };
            MaskTexture.Create();
            MaskHandle = RTHandles.Alloc(MaskTexture);
        }
        return MaskHandle;
    }

    void Release()
    {
        ReleaseMask();
        ReleaseColor();
    }

    void ReleaseColor()
    {
        if (ColorTexture)
        {
            if (Camera && Camera.targetTexture == ColorTexture) Camera.targetTexture = null;
            ColorTexture.Release();
            DestroyImmediate(ColorTexture);
            ColorTexture = null;
        }
    }

    void ReleaseMask()
    {
        if (MaskHandle != null) { RTHandles.Release(MaskHandle); MaskHandle = null; }
        if (MaskTexture) { MaskTexture.Release(); DestroyImmediate(MaskTexture); MaskTexture = null; }
    }
}
