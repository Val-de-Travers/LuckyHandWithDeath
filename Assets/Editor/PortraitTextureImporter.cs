using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

// ===================== IMPORT DES PORTRAITS D'ADVERSAIRES =====================
// S'applique à toutes les textures de Assets/Images/portraits/ — y compris celles que tu
// ajouteras plus tard. Les PNG sources ne sont JAMAIS modifiés : tout se passe à l'import.
//
// 1) RENDU « PIXELISÉ / TROP NET »
//    Les dessins font ~2000 px et s'affichent sur ~220 px. Sans mipmaps, chaque pixel à l'écran
//    ne lit que 4 texels sur la centaine qu'il recouvre : c'est l'aspect crénelé, granuleux,
//    qui scintille. On active les mipmaps (versions pré-réduites, filtrées proprement) avec un
//    filtrage trilinéaire, et on plafonne la texture à 1024 px — bien au-delà de sa taille
//    affichée, même en 4K, et plus léger en mémoire pour la version WebGL.
//
// 2) LISERÉ BLANC SUR LES BORDS
//    Les dessins ont été détourés depuis un fond blanc : l'anticrénelage du bord a mélangé le
//    trait avec ce blanc (mesuré : 26 à 39 % des pixels semi-transparents du bord sont
//    quasi blancs). Sur le fond sombre du portrait, ce blanc ressort en liseré.
//    Correctif « defringe » : chaque pixel non opaque reprend la COULEUR du pixel opaque le plus
//    proche, son alpha restant inchangé. Le bord garde sa douceur, mais dans la teinte du trait.
//    Les zones opaques ne sont pas touchées : les blancs voulus du dessin (col, reflets) restent.
public class PortraitTextureImporter : AssetPostprocessor
{
    const string Folder = "Assets/Images/portraits/";

    // Taille maximale. 1024 suffit largement pour un portrait affiché ~220 px de haut.
    const int MaxSize = 1024;

    // Seuil à partir duquel un pixel est considéré comme opaque (source de couleur).
    const byte OpaqueAlpha = 250;

    // Incrémenter pour forcer la réimportation des portraits après une modification ici.
    public override uint GetVersion() => 2;

    static bool IsPortrait(string path) =>
        path.Replace('\\', '/').StartsWith(Folder, System.StringComparison.OrdinalIgnoreCase);

    void OnPreprocessTexture()
    {
        if (!IsPortrait(assetPath)) return;
        var ti = (TextureImporter)assetImporter;

        ti.mipmapEnabled = true;
        ti.mipmapFilter = TextureImporterMipFilter.KaiserFilter; // mips plus nets que la boîte simple
        ti.mipMapBias = 0f;
        ti.filterMode = FilterMode.Trilinear;                     // fondu entre deux niveaux de mip
        ti.anisoLevel = 1;
        ti.alphaIsTransparency = true;
        ti.sRGBTexture = true;
        ti.maxTextureSize = MaxSize;
        ti.textureCompression = TextureImporterCompression.CompressedHQ; // bords alpha propres (BC7)

        // Les réglages par plateforme écrasent ceux par défaut : on y reporte le plafond.
        foreach (var platform in new[] { "Standalone", "WebGL" })
        {
            var ps = ti.GetPlatformTextureSettings(platform);
            if (!ps.overridden) continue;
            ps.maxTextureSize = Mathf.Min(ps.maxTextureSize, MaxSize);
            ti.SetPlatformTextureSettings(ps);
        }
    }

    void OnPostprocessTexture(Texture2D tex)
    {
        if (!IsPortrait(assetPath)) return;

        // On ne retouche que le niveau 0, puis Apply(true) régénère les mips depuis la version
        // nettoyée : aucun niveau réduit ne réintroduit le blanc.
        var px = tex.GetPixels32(0);
        if (!Defringe(px, tex.width, tex.height)) return;
        tex.SetPixels32(px, 0);
        tex.Apply(updateMipmaps: true);
    }

    // Propagation en largeur depuis les pixels opaques : chaque pixel non opaque reçoit la
    // couleur de l'opaque le plus proche. Renvoie false si la texture n'a rien à nettoyer.
    static bool Defringe(Color32[] px, int w, int h)
    {
        int n = px.Length;
        var done = new bool[n];
        var queue = new Queue<int>(n / 8);
        bool anyNonOpaque = false;

        for (int i = 0; i < n; i++)
        {
            if (px[i].a >= OpaqueAlpha) { done[i] = true; queue.Enqueue(i); }
            else anyNonOpaque = true;
        }
        if (!anyNonOpaque || queue.Count == 0) return false;

        while (queue.Count > 0)
        {
            int i = queue.Dequeue();
            int x = i % w, y = i / w;
            var src = px[i];
            Visit(x + 1, y); Visit(x - 1, y); Visit(x, y + 1); Visit(x, y - 1);

            void Visit(int nx, int ny)
            {
                if (nx < 0 || ny < 0 || nx >= w || ny >= h) return;
                int j = ny * w + nx;
                if (done[j]) return;
                done[j] = true;
                // Couleur héritée, alpha conservé : la douceur du bord reste intacte.
                px[j] = new Color32(src.r, src.g, src.b, px[j].a);
                queue.Enqueue(j);
            }
        }
        return true;
    }
}
