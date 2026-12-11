// Reproduction du compositing Blender du menu, en une passe plein écran après le post-process URP :
//   1. RGB to BW             → luminance Rec.709 (mêmes coefficients que Blender)
//   2. Bright/Contrast       → formule du nœud Blender (valeurs en « unités Blender »)
//   3. Dithering             → pixelisation par blocs + quantification à N niveaux + matrice de Bayer 8x8
//   4. Chromatic aberration  → décalage horizontal des canaux R et B (mode « Offset / Horizontal »)
// Les valeurs viennent du VolumeComponent BlenderCompositing via BlenderCompositingFeature.
//
// ZONE ADOUCIE : un rectangle de l'écran (le panneau d'Options du menu) peut recevoir des réglages
// plus doux (pixelisation, trame, niveaux, aberration) pour rester lisible, le reste de l'image
// gardant le compositing complet. Hors zone, le coût est inchangé.
Shader "Hidden/LHWD/BlenderCompositing"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        ZWrite Off Cull Off ZTest Always

        Pass
        {
            Name "BlenderCompositing"

            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag

            // Core.hlsl d'URP d'abord : il définit TEXTURE2D_X & co. dont Blit.hlsl a besoin.
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

            float  _Grayscale;        // 0/1
            float  _KeepEnabled;      // 0/1 : garde une couleur dans le N&B
            float  _KeepMode;         // 0 = masque (calque texte), 1 = teinte partout, 2 = masque x teinte
            TEXTURE2D_X(_KeepMask);   // alpha = couverture des objets à garder en couleur (UI_Couleur)
            TEXTURE2D(_KeepMask2);    // idem pour les libellés 3D, rendu par la caméra du décor (plein écran)
            float  _HasMask2;
            float  _KeepHues[6];      // teintes conservées, 0..1 (RgbToHsv)
            float  _KeepHueCount;     // nombre de teintes actives (1..6)
            float  _PixelateFilter;   // 1 = moyenne du bloc, 0 = pixel au centre
            float  _KeepHueTol;       // demi-largeur de teinte pleinement conservée, 0..0.5
            float  _KeepSoft;         // transition au-delà de la tolérance, 0..0.5
            float  _KeepMinSat;       // saturation minimale pour être considéré coloré
            float  _Brightness;       // unités Blender (-100..100)
            float  _Contrast;         // unités Blender (-100..100)
            float  _DitherIntensity;  // 0..1
            float  _Pixelate;         // taille d'un bloc, en pixels (>= 1)
            float  _ColorAmount;      // nombre de niveaux par canal (>= 2)
            float  _ChromaticOffset;  // décalage R/B, en pixels écran
            float  _ChromaticAngle;   // direction du décalage, en radians (0 = horizontal)
            float2 _TexSize;          // taille de l'image, en pixels

            // Zone adoucie (UV écran : xMin, yMin, xMax, yMax) et ses réglages.
            float4 _SoftRect;
            float  _SoftWeight;       // 0 = pas de zone, 1 = réglages doux pleinement appliqués
            float  _SoftPixelate;
            float  _SoftDither;
            float  _SoftColorAmount;
            float  _SoftChromatic;

            // Réglages du dithering/aberration pour un passage (complet ou adouci).
            struct Params { float pixelate; float dither; float colorAmount; float chromatic; };

            // Matrice de Bayer 8x8 (valeurs 0..63), lue par (x % 8, y % 8).
            // Calculée au lieu d'être tabulée : un tableau constant indexé par une valeur VARIABLE
            // ne tient pas dans des registres, et les compilateurs GLSL ES (donc WebGL) le traduisent
            // en cascade de comparaisons ou le rangent en mémoire — pour une poignée d'opérations
            // entières ici. La formule est l'entrelacement classique des bits de (x^y) et y, bit de
            // poids fort en premier ; elle redonne les 64 valeurs du tableau à l'identique.
            // Entrées attendues dans 0..7 (l'appelant masque par 7) : des int suffisent, et le
            // shader en utilisait déjà (le masquage « & 7 » du bloc).
            int Bayer8(int2 p)
            {
                int xc = p.x ^ p.y, yc = p.y;
                return (((xc >> 0) & 1) << 5) | (((yc >> 0) & 1) << 4)
                     | (((xc >> 1) & 1) << 3) | (((yc >> 1) & 1) << 2)
                     | (((xc >> 2) & 1) << 1) | (((yc >> 2) & 1) << 0);
            }

            // Nœud Bright/Contrast de Blender (brightness.cc) : sortie = a * entrée + b.
            float3 BrightContrast(float3 c)
            {
                float brightness = _Brightness * 0.01;
                float contrast = _Contrast * 0.01;
                float delta = contrast * 0.5;
                float a, b;
                if (contrast > 0.0)
                {
                    a = 1.0 / max(1.0 - delta * 2.0, 1e-4);
                    b = a * (brightness - delta);
                }
                else
                {
                    delta = -delta;
                    a = max(1.0 - delta * 2.0, 1e-4);
                    b = a * brightness + delta;
                }
                return max(a * c + b, 0.0);
            }

            // Couleur d'un bloc de pixelisation : un pixel au centre, ou la moyenne du bloc (Blender :
            // Scale ↓ filtré puis Pixelate). La moyenne garde les traits fins du petit texte sous forme
            // de gris au lieu de les faire sauter une fois sur deux.
            float3 SampleBlock(float2 block, float2 puv, float pixelate)
            {
                if (_PixelateFilter < 0.5 || pixelate <= 1.0)
                    return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_PointClamp, puv).rgb;

                int n = min((int)pixelate, 4);            // au plus 4x4 prélèvements par bloc
                float step = pixelate / n;
                float3 sum = 0.0;
                for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float2 uv = (block * pixelate + (float2(x, y) + 0.5) * step) / _TexSize;
                    sum += SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb;
                }
                return sum / (n * n);
            }

            // Distance de teinte circulaire (0..0.5) à la plus proche des teintes conservées.
            float HueDistance(float hue)
            {
                float best = 0.5;
                int count = (int)_KeepHueCount;
                for (int i = 0; i < 6; i++)
                {
                    if (i >= count) break;
                    float d = abs(hue - _KeepHues[i]);
                    best = min(best, min(d, 1.0 - d));
                }
                return best;
            }

            // Étapes 1 à 3 pour un BLOC de pixelisation : renvoie la couleur pixelisée, quantifiée, tramée.
            // Tout ce qui suit ne dépend de la position qu'à travers `block` — la fonction est donc
            // constante sur toute la surface d'un bloc. C'est ce qui permet au fragment de ne pas
            // refaire le calcul pour les décalages de l'aberration chromatique qui restent dans le
            // même bloc (le cas de la très grande majorité des pixels, le décalage valant une
            // fraction de pixel contre des blocs de plusieurs pixels).
            float3 CompositeBlock(float2 block, Params p)
            {
                // Centre du bloc : point de prélèvement de la couleur et des masques.
                float2 puv = (block + 0.5) * p.pixelate / _TexSize;
                float3 c = saturate(SampleBlock(block, puv, p.pixelate));

                // 1. RGB to BW — sauf la couleur conservée (teinte proche et assez saturée), qui reste en couleur.
                if (_Grayscale > 0.5)
                {
                    float3 gray = Luminance(c).xxx;
                    float keep = 0.0;
                    if (_KeepEnabled > 0.5)
                    {
                        // Masque des libellés, lu au même point que la couleur pour suivre la pixelisation.
                        float maskKeep = SAMPLE_TEXTURE2D_X(_KeepMask, sampler_PointClamp, puv).a;
                        if (_HasMask2 > 0.5) maskKeep = max(maskKeep, SAMPLE_TEXTURE2D(_KeepMask2, sampler_PointClamp, puv).a);

                        float3 hsv = RgbToHsv(c);
                        float dh = HueDistance(hsv.x);
                        float hueMask = 1.0 - smoothstep(_KeepHueTol, _KeepHueTol + _KeepSoft, dh);
                        float satMask = smoothstep(max(_KeepMinSat - 0.1, 0.0), _KeepMinSat, hsv.y);
                        float hueKeep = hueMask * satMask;

                        // 0 masque · 1 teinte · 2 masque ET teinte · 3 masque OU teinte
                        keep = _KeepMode < 0.5 ? maskKeep
                             : _KeepMode < 1.5 ? hueKeep
                             : _KeepMode < 2.5 ? maskKeep * hueKeep
                             : max(maskKeep, hueKeep);
                    }
                    c = lerp(gray, c, keep);
                }

                // 2. Bright / Contrast
                c = BrightContrast(c);

                // 3. Quantification + Bayer : le motif suit la grille des blocs pour rester net après pixelisation.
                int2 cell = int2(block) & 7;
                float threshold = (Bayer8(cell) + 0.5) / 64.0;                  // 0..1
                float levels = max(p.colorAmount - 1.0, 1.0);
                float3 dithered = round(c * levels + (threshold - 0.5) * p.dither) / levels;
                return saturate(dithered);
            }

            // Bloc de pixelisation contenant un point de l'écran.
            float2 BlockOf(float2 uv, float pixelate) { return floor(uv * _TexSize / pixelate); }

            // Compositing complet d'un pixel avec un jeu de réglages.
            float3 Composite(float2 uv, Params p)
            {
                float2 block = BlockOf(uv, p.pixelate);
                float3 center = CompositeBlock(block, p);
                float r = center.r, b = center.b;

                // 4. Aberration chromatique : R et B décalés en sens opposés le long d'une direction.
                // Le compositing étant constant par bloc, on ne le refait que pour les pixels dont le
                // décalage franchit une frontière de bloc — à décalage sous-pixellique, une petite
                // minorité. Le résultat est identique au triple calcul, au bit près.
                if (p.chromatic > 0.0)
                {
                    float2 dir = float2(cos(_ChromaticAngle), sin(_ChromaticAngle)) * p.chromatic / _TexSize;
                    float2 blockR = BlockOf(uv + dir, p.pixelate);
                    float2 blockB = BlockOf(uv - dir, p.pixelate);
                    if (any(blockR != block)) r = CompositeBlock(blockR, p).r;
                    if (any(blockB != block)) b = CompositeBlock(blockB, p).b;
                }
                return float3(r, center.g, b);
            }

            float4 Frag(Varyings input) : SV_Target
            {
                UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
                float2 uv = input.texcoord;

                Params full;
                full.pixelate = _Pixelate; full.dither = _DitherIntensity;
                full.colorAmount = _ColorAmount; full.chromatic = _ChromaticOffset;

                bool inSoft = _SoftWeight > 0.0 && all(uv >= _SoftRect.xy) && all(uv <= _SoftRect.zw);
                if (!inSoft) return float4(Composite(uv, full), 1.0);

                Params soft;
                soft.pixelate = _SoftPixelate; soft.dither = _SoftDither;
                soft.colorAmount = _SoftColorAmount; soft.chromatic = _SoftChromatic;
                float3 softColor = Composite(uv, soft);
                if (_SoftWeight >= 0.999) return float4(softColor, 1.0);

                // Fondu d'ouverture / fermeture : seul moment où les deux passages sont calculés.
                return float4(lerp(Composite(uv, full), softColor, _SoftWeight), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
