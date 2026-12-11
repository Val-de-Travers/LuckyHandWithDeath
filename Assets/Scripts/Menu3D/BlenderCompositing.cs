using System;
using UnityEngine;
using UnityEngine.Rendering;

// ============================ COMPOSITING BLENDER (override de Volume) ============================
// Reproduit la chaîne du compositeur Blender de la scène du menu :
//   RGB to BW → Bright/Contrast → Dithering (Bayer 8x8, pixelisation, N couleurs) → Aberration chromatique
// Les valeurs sont celles des nœuds Blender, dans leurs unités, pour pouvoir les recopier telles quelles.
//
// L'effet est rendu par BlenderCompositingFeature (Renderer Feature) avec le shader
// Hidden/LHWD/BlenderCompositing, après le post-process URP (tonemapping, bloom…), comme dans Blender
// où le compositing vient après le rendu. Il ne s'exécute que là où un Volume l'active (« Enabled ») :
// les caméras du jeu (portrait, dés) n'en ont aucun et ne sont donc pas touchées.
// =================================================================================================

/// <summary>Où la couleur est conservée dans le noir et blanc.</summary>
public enum KeepColorSource
{
    /// <summary>Seulement les objets des calques « Keep Color Layers » de la feature (libellés du menu).</summary>
    TextLayer,
    /// <summary>Partout où la teinte est proche de la couleur de référence (décor compris).</summary>
    HueEverywhere,
    /// <summary>Les objets des calques, et seulement leurs pixels de la bonne teinte.</summary>
    TextLayerAndHue,
    /// <summary>Les objets des calques, PLUS tout ce qui a une des teintes de référence (jeu : icônes, dés…).</summary>
    TextLayerOrHue,
}

[Serializable]
public sealed class KeepColorSourceParameter : VolumeParameter<KeepColorSource>
{
    public KeepColorSourceParameter(KeepColorSource value, bool overrideState = false) : base(value, overrideState) { }
}

[Serializable, VolumeComponentMenu("LHWD/Compositing Blender (menu)")]
public sealed class BlenderCompositing : VolumeComponent
{
    [Tooltip("Interrupteur général. Laisse à false hors du menu.")]
    public BoolParameter enabled = new BoolParameter(false);

    [Header("1. RGB to BW")]
    public BoolParameter grayscale = new BoolParameter(true);

    [Header("1b. Couleur conservée dans le N&B")]
    [Tooltip("Les pixels de cette teinte gardent leur couleur (style Sin City).")]
    public BoolParameter keepColor = new BoolParameter(true);
    [Tooltip("Text Layer : seuls les libellés du menu (calque « MenuText ») gardent leur couleur. " +
             "Hue Everywhere : tout ce qui a la teinte de référence, décor compris. " +
             "Text Layer And Hue : les libellés, mais seulement leurs pixels de la bonne teinte.")]
    public KeepColorSourceParameter keepSource = new KeepColorSourceParameter(KeepColorSource.TextLayer);
    [Tooltip("Nombre de couleurs de référence utilisées (1 à 6, dans l'ordre ci-dessous).")]
    public ClampedIntParameter keepColorCount = new ClampedIntParameter(1, 1, 6);
    [Tooltip("Couleur de référence 1 pour les modes par teinte. E34C4C (rouge) par défaut.")]
    public ColorParameter keepColorValue = new ColorParameter(new Color(0.890f, 0.298f, 0.298f), false, false, true);
    [Tooltip("Couleur 2. D9B83E (jaune) par défaut.")]
    public ColorParameter keepColor2 = new ColorParameter(new Color(0.851f, 0.722f, 0.243f), false, false, true);
    [Tooltip("Couleur 3. 4C90E3 (bleu) par défaut.")]
    public ColorParameter keepColor3 = new ColorParameter(new Color(0.298f, 0.565f, 0.890f), false, false, true);
    [Tooltip("Couleur 4. 4CE377 (vert) par défaut.")]
    public ColorParameter keepColor4 = new ColorParameter(new Color(0.298f, 0.890f, 0.467f), false, false, true);
    public ColorParameter keepColor5 = new ColorParameter(Color.white, false, false, true);
    public ColorParameter keepColor6 = new ColorParameter(Color.white, false, false, true);
    [Tooltip("Écart de teinte toléré autour de la référence, en degrés (pleinement conservé).")]
    public ClampedFloatParameter keepHueTolerance = new ClampedFloatParameter(18f, 0f, 180f);
    [Tooltip("Largeur de la transition vers le gris au-delà de la tolérance, en degrés.")]
    public ClampedFloatParameter keepSoftness = new ClampedFloatParameter(12f, 0f, 90f);
    [Tooltip("Saturation minimale pour être considéré comme coloré (évite de garder les gris rougeâtres).")]
    public ClampedFloatParameter keepMinSaturation = new ClampedFloatParameter(0.3f, 0f, 1f);

    [Header("2. Bright / Contrast (unités du nœud Blender)")]
    public ClampedFloatParameter brightness = new ClampedFloatParameter(0f, -100f, 100f);
    public ClampedFloatParameter contrast = new ClampedFloatParameter(1f, -100f, 100f);

    [Header("3. Dithering (Bayer 8x8)")]
    [Tooltip("Force de la trame. 0 = quantification sèche, 1 = trame pleine.")]
    public ClampedFloatParameter ditherIntensity = new ClampedFloatParameter(0.476f, 0f, 1f);
    [Tooltip("Taille des blocs de pixelisation, en pixels écran. 1 = pas de pixelisation.")]
    public ClampedIntParameter pixelate = new ClampedIntParameter(2, 1, 16);
    [Tooltip("Moyenne du bloc (comme Scale ↓ + Pixelate dans Blender) au lieu d'un seul pixel au centre : " +
             "les traits fins (petit texte) deviennent un gris au lieu de disparaître.")]
    public BoolParameter pixelateFilter = new BoolParameter(true);
    [Tooltip("Nombre de niveaux par canal (« Color Amount »).")]
    public ClampedIntParameter colorAmount = new ClampedIntParameter(17, 2, 256);

    [Header("4. Aberration chromatique (Offset)")]
    [Tooltip("Décalage des canaux R et B, en pixels écran (le « Factor » du nœud Blender).")]
    public ClampedFloatParameter chromaticOffset = new ClampedFloatParameter(0.9f, 0f, 32f);
    [Tooltip("Direction du décalage, en degrés. 0 = horizontal, 90 = vertical.")]
    public ClampedFloatParameter chromaticAngle = new ClampedFloatParameter(0f, -180f, 180f);

    public bool IsActive() => enabled.value && active;

    /// <summary>Teintes (0..1) des couleurs de référence actives, dans l'ordre.</summary>
    public int GetKeepHues(float[] hues)
    {
        var colors = new[] { keepColorValue.value, keepColor2.value, keepColor3.value, keepColor4.value, keepColor5.value, keepColor6.value };
        int n = Mathf.Clamp(keepColorCount.value, 1, Mathf.Min(colors.Length, hues.Length));
        for (int i = 0; i < n; i++)
        {
            Color.RGBToHSV(colors[i], out float h, out _, out _);
            hues[i] = h;
        }
        return n;
    }
}
