using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using UnityEngine.Rendering.RenderGraphModule;
using UnityEngine.Rendering.Universal;

// ============================ RENDERER FEATURE : COMPOSITING BLENDER ============================
// Deux passes, pilotées par le VolumeComponent BlenderCompositing :
//
//   1. « Keep colour mask » (avant le post-process, profondeur encore disponible) : dessine les objets
//      des calques « Keep Color Layers » (libellés 3D, sous-canvas UI_Couleur) dans une texture RGBA
//      transparente. L'alpha obtenu = couverture du texte, avec le lissage du SDF de TextMeshPro.
//
//   2. « Blender Compositing » (après le post-process, comme le compositeur vient après le rendu) :
//      blit plein écran avec Hidden/LHWD/BlenderCompositing, qui reçoit ce masque pour décider où la
//      couleur est conservée dans le noir et blanc.
//
// DEUX CAMÉRAS
//   · La caméra 3D (Menu3DSceneCamera) filme dans une RenderTexture affichée au fond du Canvas. Elle ne
//     fait QUE la passe 1, dans la texture masque persistante de Menu3DSceneCamera (ses libellés).
//   · La caméra UI (celle qui a le Volume) fait la passe 1 pour ses propres calques (UI_Couleur), puis
//     la passe 2 avec les deux masques : le sien et celui de la caméra 3D, qui coïncident à l'écran
//     puisque la RawImage est plein écran.
//
// INSTALLATION : Tools/Menu 3D/6. Installer le compositing. La feature ne coûte rien quand aucun Volume
// ne l'active (caméras du jeu, du portrait ou des dés).
// ================================================================================================

public sealed class BlenderCompositingFeature : ScriptableRendererFeature
{
    [Tooltip("Hidden/LHWD/BlenderCompositing (renseigné par l'outil).")]
    public Shader shader;
    [Tooltip("Calques dont les objets gardent leur couleur dans le N&B (libellés du menu).")]
    public LayerMask keepColorLayers = 0;

    /// <summary>
    /// Détail du compositing imposé par le réglage « Graphismes » (0 bas, 1 moyen, 2 élevé),
    /// tenu par <see cref="GraphicsQuality"/>. Cette passe est la plus chère du jeu : elle
    /// s'exécute sur chaque pixel de l'écran, ce qui explique que le ralenti empire en plein
    /// écran. Les deux réglages coupés ici sont ceux dont le coût est le plus élevé au regard
    /// de ce qu'ils apportent :
    ///   · le filtrage de la pixelisation (moyenne du bloc) coûte 4 prélèvements au lieu d'un ;
    ///   · l'aberration chromatique oblige à recomposer les blocs voisins sur les bords.
    /// </summary>
    public static int qualityLevel = 2;

    /// <summary>
    /// Zone de l'écran qui reçoit un compositing adouci (panneau d'Options du menu), tenue par
    /// <see cref="MenuOptionsCompositingSoftener"/>. Le reste de l'image garde les réglages du Volume.
    /// </summary>
    public struct SoftZone
    {
        public Rect uvRect;        // en UV écran (0..1, origine en bas à gauche)
        public float weight;       // 0 = inactive, 1 = réglages doux pleinement appliqués
        public float pixelate, ditherIntensity, colorAmount, chromaticOffset;
    }
    public static SoftZone softZone;

    Material material;
    MaskPass maskPass;
    CompositingPass compositingPass;

#if UNITY_EDITOR
    // Aperçu hors Play (Tools/Menu 3D/Aperçu du compositing hors Play) : mémorisé dans les préférences
    // de l'éditeur, pour composer l'UI sans la trame N&B puis vérifier le rendu final d'un clic.
    // Sans effet en Play et en build : le compositing y est toujours actif.
    const string PreviewPrefKey = "LHWD.Menu3D.CompositingPreview";
    static bool? s_editorPreview;
    public static bool EditorPreview
    {
        get { s_editorPreview ??= UnityEditor.EditorPrefs.GetBool(PreviewPrefKey, true); return s_editorPreview.Value; }
        set { s_editorPreview = value; UnityEditor.EditorPrefs.SetBool(PreviewPrefKey, value); }
    }
#endif


    public override void Create()
    {
        if (!shader) shader = Shader.Find("Hidden/LHWD/BlenderCompositing");
        if (!shader) return;
        material = CoreUtils.CreateEngineMaterial(shader);
        // requiresIntermediateTexture : même quand la caméra 3D rend dans sa RenderTexture sans post-process,
        // on veut une couleur/profondeur intermédiaires (pas le « backbuffer ») pour lire la profondeur.
        maskPass = new MaskPass { renderPassEvent = RenderPassEvent.BeforeRenderingPostProcessing, requiresIntermediateTexture = true };
        compositingPass = new CompositingPass(material, maskPass)
        {
            renderPassEvent = RenderPassEvent.AfterRenderingPostProcessing,
            requiresIntermediateTexture = true,
        };
    }

    public override void AddRenderPasses(ScriptableRenderer renderer, ref RenderingData renderingData)
    {
        if (compositingPass == null || !material) return;
        var type = renderingData.cameraData.cameraType;
        if (type == CameraType.Preview || type == CameraType.Reflection) return;

        // Caméra 3D du menu : seulement le masque de ses libellés, dans la texture persistante lue
        // ensuite par la caméra UI. Pas de compositing ici (il se fait une seule fois, sur l'UI).
        var sceneCam = Menu3DSceneCamera.Current;
        if (sceneCam && sceneCam.Camera == renderingData.cameraData.camera)
        {
            if (keepColorLayers.value != 0)
            {
                // Le masque est un ATTACHEMENT de la passe, aux côtés de la profondeur de la scène :
                // il doit faire exactement la taille à laquelle URP rend cette caméra. Ce n'est PAS
                // celle de sa RenderTexture cible — l'échelle de rendu du pipeline (réglage
                // « Graphismes ») s'applique aussi aux caméras qui dessinent dans une texture. Le
                // descripteur de cible porte déjà la taille réduite : c'est la seule source fiable,
                // recalculer l'échelle ici reviendrait à redupliquer les arrondis d'URP.
                var desc = renderingData.cameraData.cameraTargetDescriptor;
                var mask = sceneCam.EnsureMask(desc.width, desc.height);
                if (mask != null)
                {
                    maskPass.layerMask = keepColorLayers;
                    maskPass.externalTarget = mask;
                    maskPass.hasMask = false;
                    renderer.EnqueuePass(maskPass);
                }
            }
            return;
        }

#if UNITY_EDITOR
        if (!Application.isPlaying && !EditorPreview) return;   // aperçu coupé dans l'éditeur
#endif
        // Uniquement les caméras qui font du post-process : celles des dés et du portrait (rendu dans une
        // RenderTexture, post-process désactivé) ne doivent pas être compositées, l'UI qui les affiche l'est.
        // Pour la Scene view, c'est le bouton « Post Processing » de la vue.
        if (!renderingData.cameraData.postProcessEnabled) return;

        // Le stack de Volumes a déjà été évalué pour cette caméra par URP.
        var settings = VolumeManager.instance.stack.GetComponent<BlenderCompositing>();
        if (settings == null || !settings.IsActive()) return;

        compositingPass.settings = settings;
        maskPass.hasMask = false;
        maskPass.externalTarget = null;
        bool needsMask = settings.keepColor.value && settings.keepSource.value != KeepColorSource.HueEverywhere
                         && keepColorLayers.value != 0;
        if (needsMask)
        {
            maskPass.layerMask = keepColorLayers;
            renderer.EnqueuePass(maskPass);
        }
        renderer.EnqueuePass(compositingPass);
    }

    protected override void Dispose(bool disposing)
    {
        CoreUtils.Destroy(material);
        material = null;
    }

    // ------------------------------------------------------------------ PASSE 1 : MASQUE

    sealed class MaskPass : ScriptableRenderPass
    {
        static readonly List<ShaderTagId> ShaderTags = new List<ShaderTagId>
        {
            new ShaderTagId("SRPDefaultUnlit"),      // TextMeshPro et autres shaders sans LightMode
            new ShaderTagId("UniversalForward"),
            new ShaderTagId("UniversalForwardOnly"),
        };

        class PassData { public RendererListHandle list; }

        public LayerMask layerMask;
        public TextureHandle mask;
        public bool hasMask;
        /// <summary>Si renseigné, le masque est dessiné dans cette texture persistante (caméra 3D) au lieu d'une texture temporaire.</summary>
        public RTHandle externalTarget;

        public MaskPass() { profilingSampler = new ProfilingSampler("Keep colour mask"); }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            var renderingData = frameData.Get<UniversalRenderingData>();
            var lightData = frameData.Get<UniversalLightData>();
            if (resources.isActiveTargetBackBuffer) return;

            if (externalTarget != null)
            {
                var import = new ImportResourceParams { clearOnFirstUse = true, clearColor = Color.clear, discardOnLastUse = false };
                mask = renderGraph.ImportTexture(externalTarget, import);
            }
            else
            {
                var desc = renderGraph.GetTextureDesc(resources.activeColorTexture);
                desc.name = "_KeepColorMask";
                desc.format = GraphicsFormat.R8G8B8A8_UNorm;
                desc.clearBuffer = true;
                desc.clearColor = Color.clear;
                desc.depthBufferBits = 0;
                mask = renderGraph.CreateTexture(desc);
            }

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Keep colour mask", out var data, profilingSampler))
            {
                var drawing = RenderingUtils.CreateDrawingSettings(ShaderTags, renderingData, cameraData, lightData, SortingCriteria.CommonTransparent);
                var filtering = new FilteringSettings(RenderQueueRange.all, layerMask);
                data.list = renderGraph.CreateRendererList(new RendererListParams(renderingData.cullResults, drawing, filtering));
                builder.UseRendererList(data.list);
                builder.SetRenderAttachment(mask, 0);
                // Profondeur de la scène en lecture : un objet devant le texte (la main, plus tard) le masque.
                if (resources.activeDepthTexture.IsValid())
                    builder.SetRenderAttachmentDepth(resources.activeDepthTexture, AccessFlags.Read);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((PassData d, RasterGraphContext ctx) => ctx.cmd.DrawRendererList(d.list));
            }
            hasMask = true;
        }
    }

    // ------------------------------------------------------------------ PASSE 2 : COMPOSITING

    sealed class CompositingPass : ScriptableRenderPass
    {
        static readonly int GrayscaleId = Shader.PropertyToID("_Grayscale");
        static readonly int KeepEnabledId = Shader.PropertyToID("_KeepEnabled");
        static readonly int KeepModeId = Shader.PropertyToID("_KeepMode");
        static readonly int KeepMaskId = Shader.PropertyToID("_KeepMask");
        static readonly int KeepMask2Id = Shader.PropertyToID("_KeepMask2");
        static readonly int HasMask2Id = Shader.PropertyToID("_HasMask2");
        static readonly int KeepHuesId = Shader.PropertyToID("_KeepHues");
        static readonly int KeepHueCountId = Shader.PropertyToID("_KeepHueCount");
        static readonly int PixelateFilterId = Shader.PropertyToID("_PixelateFilter");
        static readonly float[] s_hues = new float[6];
        static readonly int KeepHueTolId = Shader.PropertyToID("_KeepHueTol");
        static readonly int KeepSoftId = Shader.PropertyToID("_KeepSoft");
        static readonly int KeepMinSatId = Shader.PropertyToID("_KeepMinSat");
        static readonly int BrightnessId = Shader.PropertyToID("_Brightness");
        static readonly int ContrastId = Shader.PropertyToID("_Contrast");
        static readonly int DitherIntensityId = Shader.PropertyToID("_DitherIntensity");
        static readonly int PixelateId = Shader.PropertyToID("_Pixelate");
        static readonly int ColorAmountId = Shader.PropertyToID("_ColorAmount");
        static readonly int ChromaticOffsetId = Shader.PropertyToID("_ChromaticOffset");
        static readonly int ChromaticAngleId = Shader.PropertyToID("_ChromaticAngle");
        static readonly int TexSizeId = Shader.PropertyToID("_TexSize");
        static readonly int SoftRectId = Shader.PropertyToID("_SoftRect");
        static readonly int SoftWeightId = Shader.PropertyToID("_SoftWeight");
        static readonly int SoftPixelateId = Shader.PropertyToID("_SoftPixelate");
        static readonly int SoftDitherId = Shader.PropertyToID("_SoftDither");
        static readonly int SoftColorAmountId = Shader.PropertyToID("_SoftColorAmount");
        static readonly int SoftChromaticId = Shader.PropertyToID("_SoftChromatic");

        class PassData
        {
            public Material material;
            public TextureHandle source;
            public TextureHandle mask;
            public bool hasMask;
            public TextureHandle mask2;   // masque des libellés 3D, produit par la caméra du décor
            public bool hasMask2;
        }

        readonly Material material;
        readonly MaskPass maskPass;
        public BlenderCompositing settings;

        public CompositingPass(Material material, MaskPass maskPass)
        {
            this.material = material;
            this.maskPass = maskPass;
            profilingSampler = new ProfilingSampler("Blender Compositing");
        }

        public override void RecordRenderGraph(RenderGraph renderGraph, ContextContainer frameData)
        {
            var resources = frameData.Get<UniversalResourceData>();
            var cameraData = frameData.Get<UniversalCameraData>();
            if (resources.isActiveTargetBackBuffer || settings == null) return;

            var source = resources.activeColorTexture;
            var desc = renderGraph.GetTextureDesc(source);
            desc.name = "_BlenderCompositingColor";
            desc.clearBuffer = false;
            desc.depthBufferBits = 0;
            var destination = renderGraph.CreateTexture(desc);

            var target = cameraData.cameraTargetDescriptor;
            bool hasMask = maskPass.hasMask && maskPass.mask.IsValid();

            // Masque des libellés 3D : produit par la caméra du décor, dans sa texture persistante.
            var sceneCam = Menu3DSceneCamera.Current;
            // Seulement pour la Game view : le masque est en coordonnées écran du jeu, pas de la Scene view.
            bool hasMask2 = sceneCam && sceneCam.MaskHandle != null && sceneCam.Camera != cameraData.camera
                            && cameraData.cameraType == CameraType.Game;
            TextureHandle mask2 = TextureHandle.nullHandle;
            if (hasMask2)
                mask2 = renderGraph.ImportTexture(sceneCam.MaskHandle, new ImportResourceParams { clearOnFirstUse = false, discardOnLastUse = false });

            bool anyMask = hasMask || hasMask2;
            // Sans masque disponible, le mode « texte » retombe sur rien, « texte + teinte » sur la teinte seule.
            var mode = settings.keepSource.value;
            float keepMode = mode == KeepColorSource.HueEverywhere ? 1f
                           : mode == KeepColorSource.TextLayerAndHue ? (anyMask ? 2f : 1f)
                           : mode == KeepColorSource.TextLayerOrHue ? (anyMask ? 3f : 1f)
                           : (anyMask ? 0f : -1f);

            material.SetFloat(GrayscaleId, settings.grayscale.value ? 1f : 0f);
            int hueCount = settings.GetKeepHues(s_hues);
            material.SetFloat(KeepEnabledId, settings.keepColor.value && keepMode >= 0f ? 1f : 0f);
            material.SetFloat(KeepModeId, keepMode);
            material.SetFloatArray(KeepHuesId, s_hues);
            material.SetFloat(KeepHueCountId, hueCount);
            material.SetFloat(PixelateFilterId, settings.pixelateFilter.value && qualityLevel >= 1 ? 1f : 0f);
            material.SetFloat(KeepHueTolId, settings.keepHueTolerance.value / 360f);
            material.SetFloat(KeepSoftId, settings.keepSoftness.value / 360f);
            material.SetFloat(KeepMinSatId, settings.keepMinSaturation.value);
            material.SetFloat(BrightnessId, settings.brightness.value);
            material.SetFloat(ContrastId, settings.contrast.value);
            material.SetFloat(DitherIntensityId, settings.ditherIntensity.value);
            material.SetFloat(PixelateId, Mathf.Max(1, settings.pixelate.value));
            material.SetFloat(ColorAmountId, Mathf.Max(2, settings.colorAmount.value));
            material.SetFloat(ChromaticOffsetId, qualityLevel >= 2 ? settings.chromaticOffset.value : 0f);
            material.SetFloat(ChromaticAngleId, settings.chromaticAngle.value * Mathf.Deg2Rad);
            material.SetVector(TexSizeId, new Vector4(target.width, target.height, 0f, 0f));

            // Zone adoucie : en coordonnées écran du jeu, donc seulement pour la Game view.
            var z = softZone;
            bool soft = z.weight > 0f && cameraData.cameraType == CameraType.Game;
            material.SetFloat(SoftWeightId, soft ? Mathf.Clamp01(z.weight) : 0f);
            material.SetVector(SoftRectId, new Vector4(z.uvRect.xMin, z.uvRect.yMin, z.uvRect.xMax, z.uvRect.yMax));
            material.SetFloat(SoftPixelateId, Mathf.Max(1f, z.pixelate));
            material.SetFloat(SoftDitherId, z.ditherIntensity);
            material.SetFloat(SoftColorAmountId, Mathf.Max(2f, z.colorAmount));
            material.SetFloat(SoftChromaticId, qualityLevel >= 2 ? z.chromaticOffset : 0f);

            using (var builder = renderGraph.AddRasterRenderPass<PassData>("Blender Compositing", out var data, profilingSampler))
            {
                data.material = material;
                data.source = source;
                data.hasMask = hasMask;
                data.mask = hasMask ? maskPass.mask : TextureHandle.nullHandle;
                data.hasMask2 = hasMask2;
                data.mask2 = mask2;

                builder.UseTexture(source);
                if (hasMask) builder.UseTexture(data.mask);
                if (hasMask2) builder.UseTexture(data.mask2);
                builder.SetRenderAttachment(destination, 0);
                builder.AllowPassCulling(false);
                builder.SetRenderFunc((PassData d, RasterGraphContext ctx) =>
                {
                    if (d.hasMask) d.material.SetTexture(KeepMaskId, (RTHandle)d.mask);
                    else d.material.SetTexture(KeepMaskId, Texture2D.blackTexture);
                    if (d.hasMask2) d.material.SetTexture(KeepMask2Id, (RTHandle)d.mask2);
                    else d.material.SetTexture(KeepMask2Id, Texture2D.blackTexture);
                    d.material.SetFloat(HasMask2Id, d.hasMask2 ? 1f : 0f);
                    Blitter.BlitTexture(ctx.cmd, d.source, new Vector4(1f, 1f, 0f, 0f), d.material, 0);
                });
            }
            resources.cameraColor = destination;
        }
    }
}
