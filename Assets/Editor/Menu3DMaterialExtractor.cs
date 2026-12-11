// Assets/Editor/Menu3DMaterialExtractor.cs
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools/Menu 3D/1b : sort les textures et les matériaux du FBX et branche ce que l'importeur
/// URP ne sait pas faire.
///
/// POURQUOI LIRE LE FBX SOI-MÊME
///   · Un FBX exporté avec « Embed Textures » garde ses images à l'intérieur. Unity ne les
///     expose pas comme sous-assets et ne les extrait qu'au clic sur un bouton de l'Inspector.
///   · Même extraites, l'importeur FBX d'URP ne lit que la couleur de base et la normal map
///     (FBXMaterialDescriptionPreprocessor). Les cartes metallic / roughness sont ignorées.
///   · Les noms de textures ne suivent pas toujours ceux des matériaux (Upper_Crate_Edge_01 →
///     Crate_Upper_Border_02_color.jpg) : seul le graphe de connexions du FBX fait foi.
///   Le format binaire FBX est simple et documenté ; on le lit donc directement pour obtenir,
///   pour chaque matériau, ses textures par rôle (Blender écrit : DiffuseColor = base,
///   NormalMap = normale, ShininessExponent = roughness, ReflectionFactor = metallic,
///   EmissiveColor = émission) et le contenu des images embarquées.
///
/// CE QUE FAIT L'OUTIL
///   1. Écrit les images embarquées dans <dossier du FBX>/Textures (ou les copie depuis leur
///      chemin d'origine si elles ne sont pas embarquées).
///   2. Extrait les matériaux dans <dossier du FBX>/Materials (ils deviennent éditables).
///   3. Pour chaque matériau : base, normale, émission, et une carte <nom>_MetallicSmoothness.png
///      (R = metallic, A = 1 − roughness) branchée sur le Metallic Map du shader URP Lit.
/// Rejouable : les fichiers déjà présents ne sont pas réécrits.
/// </summary>
public static class Menu3DMaterialExtractor
{
    const string PropBase = "DiffuseColor";
    const string PropNormal = "NormalMap";
    const string PropBump = "Bump";
    const string PropRoughness = "ShininessExponent";
    const string PropMetallic = "ReflectionFactor";
    const string PropEmission = "EmissiveColor";

    class FbxMaterial
    {
        public string name;
        public Dictionary<string, string> texturesByRole = new Dictionary<string, string>(); // rôle FBX → chemin asset
    }

    [MenuItem("Tools/Menu 3D/1b. Extraire textures + matériaux (Metallic-Smoothness)")]
    public static void Run()
    {
        var importer = Menu3DSceneSetup.FindModelImporter(out string fbxPath);
        if (importer == null)
        {
            EditorUtility.DisplayDialog("Menu 3D",
                $"Sélectionne le FBX du menu dans le Project (ou dépose-le dans {Menu3DSceneSetup.ModelsFolder}/).", "OK");
            return;
        }

        string dir = Path.GetDirectoryName(fbxPath).Replace('\\', '/');
        string texDir = dir + "/Textures";
        string matDir = dir + "/Materials";

        try
        {
            EditorUtility.DisplayProgressBar("Menu 3D", "Lecture du FBX…", 0.05f);
            var fbxMaterials = ReadFbx(fbxPath, texDir, out string readError);
            if (fbxMaterials == null)
            {
                EditorUtility.DisplayDialog("Menu 3D", readError, "OK");
                return;
            }

            EditorUtility.DisplayProgressBar("Menu 3D", "Import des textures…", 0.35f);
            AssetDatabase.Refresh();
            ApplyTextureImportSettings(fbxMaterials);

            EditorUtility.DisplayProgressBar("Menu 3D", "Extraction des matériaux…", 0.5f);
            var materials = ExtractMaterials(importer, fbxPath, matDir);

            EditorUtility.DisplayProgressBar("Menu 3D", "Branchement des textures…", 0.65f);
            var report = AssignTextures(fbxMaterials, materials, texDir);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[Menu 3D] Matériaux :\n" + string.Join("\n", report));
            EditorUtility.DisplayDialog("Menu 3D", string.Join("\n", report), "OK");
        }
        finally
        {
            EditorUtility.ClearProgressBar();
        }
    }

    // ------------------------------------------------------------------ LECTURE DU FBX

    /// <summary>Écrit les images dans texDir et renvoie, par matériau FBX, ses textures par rôle.</summary>
    static List<FbxMaterial> ReadFbx(string fbxPath, string texDir, out string error)
    {
        error = null;
        var roots = FbxBinary.Parse(File.ReadAllBytes(fbxPath));
        if (roots == null)
        {
            error = "Ce FBX n'est pas au format binaire (export ASCII ?). Ré-exporte depuis Blender en binaire (réglage par défaut).";
            return null;
        }
        var objects = roots.FirstOrDefault(n => n.name == "Objects");
        var connections = roots.FirstOrDefault(n => n.name == "Connections");
        if (objects == null || connections == null) { error = "FBX sans sections Objects/Connections."; return null; }

        var videos = new Dictionary<long, FbxBinary.Node>();
        var textures = new Dictionary<long, FbxBinary.Node>();
        var materials = new Dictionary<long, FbxMaterial>();
        foreach (var n in objects.children)
        {
            if (n.props.Count < 2 || !(n.props[0] is long id)) continue;
            switch (n.name)
            {
                case "Video": videos[id] = n; break;
                case "Texture": textures[id] = n; break;
                case "Material": materials[id] = new FbxMaterial { name = FbxBinary.CleanName(n.props[1] as string) }; break;
            }
        }

        // Texture → Video (OO), Texture → Material.Propriété (OP)
        var textureVideo = new Dictionary<long, long>();
        var textureUses = new List<(long tex, long mat, string prop)>();
        foreach (var c in connections.children)
        {
            if (c.name != "C" || c.props.Count < 3 || !(c.props[0] is string kind)) continue;
            long src = FbxBinary.AsLong(c.props[1]), dst = FbxBinary.AsLong(c.props[2]);
            if (kind == "OO" && videos.ContainsKey(src) && textures.ContainsKey(dst)) textureVideo[dst] = src;
            else if (kind == "OP" && textures.ContainsKey(src) && materials.ContainsKey(dst) && c.props.Count >= 4)
                textureUses.Add((src, dst, c.props[3] as string));
        }

        // Écriture des images (une fois par texture).
        Directory.CreateDirectory(texDir);
        var written = new Dictionary<long, string>();
        int count = 0;
        foreach (var (texId, _, _) in textureUses)
        {
            if (written.ContainsKey(texId)) continue;
            written[texId] = WriteTexture(textures[texId], textureVideo.TryGetValue(texId, out long vid) ? videos[vid] : null, fbxPath, texDir);
            count++;
        }
        Debug.Log($"[Menu 3D] {written.Values.Count(v => v != null)}/{count} textures disponibles dans {texDir}.");

        foreach (var (texId, matId, prop) in textureUses)
            if (written[texId] != null && !materials[matId].texturesByRole.ContainsKey(prop))
                materials[matId].texturesByRole[prop] = written[texId];

        return materials.Values.ToList();
    }

    /// <summary>Écrit l'image (contenu embarqué, sinon copie du fichier d'origine). Renvoie le chemin asset ou null.</summary>
    static string WriteTexture(FbxBinary.Node texture, FbxBinary.Node video, string fbxPath, string texDir)
    {
        string rel = FbxBinary.ChildString(texture, "RelativeFilename") ?? FbxBinary.ChildString(texture, "FileName") ?? "";
        string abs = FbxBinary.ChildString(texture, "FileName") ?? "";
        string fileName = Path.GetFileName(rel.Replace('\\', '/'));
        if (string.IsNullOrEmpty(fileName)) fileName = Path.GetFileName(abs.Replace('\\', '/'));
        if (string.IsNullOrEmpty(fileName)) return null;

        byte[] content = video != null ? FbxBinary.ChildBytes(video, "Content") : null;
        if (content == null || content.Length == 0)
        {
            // Pas embarqué : on tente le chemin d'origine, puis à côté du FBX.
            string[] candidates =
            {
                abs.Replace('\\', '/'),
                Path.Combine(Path.GetDirectoryName(fbxPath), rel.Replace('\\', '/')),
                Path.Combine(Path.GetDirectoryName(fbxPath), fileName),
            };
            var src = candidates.FirstOrDefault(p => !string.IsNullOrEmpty(p) && File.Exists(p));
            if (src == null) { Debug.LogWarning($"[Menu 3D] Texture introuvable : {fileName}"); return null; }
            content = File.ReadAllBytes(src);
        }

        // Le nom annoncé peut mentir sur le format (un .exr annoncé, un PNG embarqué) : on regarde les octets.
        string ext = Path.GetExtension(fileName).ToLowerInvariant();
        string realExt = SniffExtension(content) ?? ext;
        if (realExt != ext) fileName = Path.GetFileNameWithoutExtension(fileName) + realExt;

        string dst = texDir + "/" + fileName;
        if (!File.Exists(dst)) File.WriteAllBytes(dst, content);
        return dst;
    }

    static string SniffExtension(byte[] b)
    {
        if (b.Length < 4) return null;
        if (b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return ".png";
        if (b[0] == 0xFF && b[1] == 0xD8) return ".jpg";
        if (b[0] == 0x76 && b[1] == 0x2F && b[2] == 0x31 && b[3] == 0x01) return ".exr";
        return null;
    }

    // ------------------------------------------------------------------ IMPORT DES TEXTURES

    static void ApplyTextureImportSettings(List<FbxMaterial> fbxMaterials)
    {
        foreach (var m in fbxMaterials)
        foreach (var (role, path) in m.texturesByRole.Select(kv => (kv.Key, kv.Value)))
        {
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (!ti) continue;
            bool changed = false;
            if (role == PropNormal || role == PropBump)
            {
                if (ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; changed = true; }
            }
            else if (role == PropRoughness || role == PropMetallic)
            {
                if (ti.sRGBTexture) { ti.sRGBTexture = false; changed = true; }
            }
            if (changed) ti.SaveAndReimport();
        }
    }

    // ------------------------------------------------------------------ MATÉRIAUX

    /// <summary>Extrait les matériaux encore embarqués, puis renvoie nom FBX → matériau asset.</summary>
    static Dictionary<string, Material> ExtractMaterials(ModelImporter importer, string fbxPath, string matDir)
    {
        Directory.CreateDirectory(matDir);
        AssetDatabase.Refresh();

        bool any = false;
        foreach (var m in AssetDatabase.LoadAllAssetsAtPath(fbxPath).OfType<Material>())
        {
            string dst = $"{matDir}/{Sanitize(m.name)}.mat";
            if (File.Exists(dst)) continue;
            string error = AssetDatabase.ExtractAsset(m, dst);
            if (!string.IsNullOrEmpty(error)) Debug.LogWarning($"[Menu 3D] Matériau {m.name} : {error}");
            else any = true;
        }
        if (any)
        {
            AssetDatabase.WriteImportSettingsIfDirty(fbxPath);
            AssetDatabase.ImportAsset(fbxPath, ImportAssetOptions.ForceUpdate);
        }

        // La table de remap de l'importeur donne le lien exact nom FBX → asset.
        var result = new Dictionary<string, Material>();
        foreach (var kv in importer.GetExternalObjectMap())
            if (kv.Key.type == typeof(Material) && kv.Value is Material mat) result[kv.Key.name] = mat;

        // Secours : par nom de fichier.
        foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { matDir }))
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
            if (mat && !result.ContainsValue(mat)) result[mat.name] = mat;
        }
        return result;
    }

    static Material FindMaterial(Dictionary<string, Material> materials, string fbxName)
    {
        if (materials.TryGetValue(fbxName, out var m)) return m;
        string key = Normalize(fbxName);
        return materials.FirstOrDefault(kv => Normalize(kv.Key) == key).Value;
    }

    static List<string> AssignTextures(List<FbxMaterial> fbxMaterials, Dictionary<string, Material> materials, string texDir)
    {
        var report = new List<string>();
        foreach (var fm in fbxMaterials)
        {
            if (fm.texturesByRole.Count == 0) { report.Add($"  · {fm.name} : couleur unie (pas de texture)"); continue; }
            var mat = FindMaterial(materials, fm.name);
            if (!mat) { report.Add($"  ✗ {fm.name} : matériau asset introuvable"); continue; }
            if (!mat.HasProperty("_BaseMap")) { report.Add($"  ✗ {mat.name} : shader non URP Lit, ignoré"); continue; }

            Undo.RecordObject(mat, "Textures du menu 3D");
            var done = new List<string>();

            if (fm.texturesByRole.TryGetValue(PropBase, out var basePath))
            {
                mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(basePath));
                mat.SetColor("_BaseColor", Color.white);
                done.Add("base");
            }
            string normalPath = fm.texturesByRole.TryGetValue(PropNormal, out var np) ? np
                              : fm.texturesByRole.TryGetValue(PropBump, out var bp) ? bp : null;
            if (normalPath != null)
            {
                mat.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));
                mat.EnableKeyword("_NORMALMAP");
                done.Add("normale");
            }
            if (fm.texturesByRole.TryGetValue(PropEmission, out var emPath))
            {
                mat.SetTexture("_EmissionMap", AssetDatabase.LoadAssetAtPath<Texture2D>(emPath));
                if (mat.GetColor("_EmissionColor").maxColorComponent <= 0f) mat.SetColor("_EmissionColor", Color.white);
                mat.EnableKeyword("_EMISSION");
                mat.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
                done.Add("émission");
            }

            fm.texturesByRole.TryGetValue(PropMetallic, out var metalPath);
            fm.texturesByRole.TryGetValue(PropRoughness, out var roughPath);
            if (metalPath != null || roughPath != null)
            {
                string outPath = $"{texDir}/{Sanitize(fm.name)}_MetallicSmoothness.png";
                if (!File.Exists(outPath))
                {
                    PackMetallicSmoothness(metalPath, roughPath, outPath);
                    AssetDatabase.ImportAsset(outPath);
                }
                var ti = AssetImporter.GetAtPath(outPath) as TextureImporter;
                if (ti && (ti.sRGBTexture || ti.alphaIsTransparency))
                {
                    ti.sRGBTexture = false; ti.alphaIsTransparency = false; ti.SaveAndReimport();
                }
                mat.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(outPath));
                mat.SetFloat("_Metallic", 1f);                 // la carte fait foi
                mat.SetFloat("_Smoothness", 1f);               // idem (canal A)
                mat.SetFloat("_SmoothnessTextureChannel", 0f); // Metallic Alpha
                mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                done.Add(metalPath != null && roughPath != null ? "metallic+smoothness" : metalPath != null ? "metallic" : "smoothness");
            }

            EditorUtility.SetDirty(mat);
            report.Add($"  ✓ {mat.name} : {string.Join(", ", done)}");
        }
        return report;
    }

    // ------------------------------------------------------------------ EMPAQUETAGE

    /// <summary>R = metallic, A = 1 − roughness, comme l'attend URP Lit (Metallic Alpha).</summary>
    static void PackMetallicSmoothness(string metalPath, string roughPath, string outPath)
    {
        var metal = metalPath != null ? LoadPixels(metalPath) : null;
        var rough = roughPath != null ? LoadPixels(roughPath) : null;
        var reference = metal ?? rough;
        int w = reference.width, h = reference.height;
        if (metal && rough) { w = Mathf.Max(metal.width, rough.width); h = Mathf.Max(metal.height, rough.height); }

        var px = new Color32[w * h];
        bool sameSize = (!metal || (metal.width == w && metal.height == h)) && (!rough || (rough.width == w && rough.height == h));
        if (sameSize)
        {
            var m = metal ? metal.GetPixels32() : null;
            var r = rough ? rough.GetPixels32() : null;
            for (int i = 0; i < px.Length; i++)
            {
                byte met = m != null ? m[i].r : (byte)0;
                byte smooth = r != null ? (byte)(255 - r[i].r) : (byte)128;
                px[i] = new Color32(met, met, met, smooth);
            }
        }
        else
        {
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h;
                float met = metal ? metal.GetPixelBilinear(u, v).r : 0f;
                float smooth = rough ? 1f - rough.GetPixelBilinear(u, v).r : 0.5f;
                byte mb = (byte)Mathf.RoundToInt(met * 255f);
                px[y * w + x] = new Color32(mb, mb, mb, (byte)Mathf.RoundToInt(Mathf.Clamp01(smooth) * 255f));
            }
        }

        var outTex = new Texture2D(w, h, TextureFormat.RGBA32, false, true);
        outTex.SetPixels32(px);
        File.WriteAllBytes(outPath, outTex.EncodeToPNG());
        UnityEngine.Object.DestroyImmediate(outTex);
        if (metal) UnityEngine.Object.DestroyImmediate(metal);
        if (rough) UnityEngine.Object.DestroyImmediate(rough);
    }

    /// <summary>
    /// Pixels lisibles d'une image : PNG/JPG lus depuis le disque (valeurs brutes, sans sRGB ni
    /// compression) ; autres formats (EXR…) via l'asset importé, copié par le GPU.
    /// </summary>
    static Texture2D LoadPixels(string assetPath)
    {
        string ext = Path.GetExtension(assetPath).ToLowerInvariant();
        if (ext == ".png" || ext == ".jpg" || ext == ".jpeg")
        {
            var t = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            if (t.LoadImage(File.ReadAllBytes(assetPath))) return t;
            UnityEngine.Object.DestroyImmediate(t);
        }
        var src = AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        if (!src) { Debug.LogWarning($"[Menu 3D] Image illisible : {assetPath}"); return null; }
        var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var prev = RenderTexture.active;
        Graphics.Blit(src, rt);
        RenderTexture.active = rt;
        var copy = new Texture2D(src.width, src.height, TextureFormat.RGBA32, false, true);
        copy.ReadPixels(new Rect(0, 0, src.width, src.height), 0, 0);
        copy.Apply();
        RenderTexture.active = prev;
        RenderTexture.ReleaseTemporary(rt);
        return copy;
    }

    // ------------------------------------------------------------------ UTILITAIRES

    static string Sanitize(string name)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
        return name.Trim();
    }

    static string Normalize(string s) => new string(s.ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());
}

/// <summary>Lecteur minimal du format FBX binaire : arbre de nœuds, propriétés scalaires, chaînes et blocs bruts.</summary>
static class FbxBinary
{
    public class Node
    {
        public string name;
        public List<object> props = new List<object>();
        public List<Node> children = new List<Node>();
    }

    const string Magic = "Kaydara FBX Binary  ";

    public static List<Node> Parse(byte[] d)
    {
        if (d.Length < 27 || Encoding.ASCII.GetString(d, 0, Magic.Length) != Magic) return null;
        uint version = BitConverter.ToUInt32(d, 23);
        bool wide = version >= 7500; // offsets sur 64 bits à partir de FBX 2016
        int pos = 27;
        var roots = new List<Node>();
        while (pos < d.Length)
        {
            var n = ReadNode(d, ref pos, wide);
            if (n == null) break;
            roots.Add(n);
        }
        return roots;
    }

    static Node ReadNode(byte[] d, ref int pos, bool wide)
    {
        long end, nprops;
        if (wide)
        {
            if (pos + 25 > d.Length) return null;
            end = (long)BitConverter.ToUInt64(d, pos);
            nprops = (long)BitConverter.ToUInt64(d, pos + 8);
            pos += 24;
        }
        else
        {
            if (pos + 13 > d.Length) return null;
            end = BitConverter.ToUInt32(d, pos);
            nprops = BitConverter.ToUInt32(d, pos + 4);
            pos += 12;
        }
        int nameLen = d[pos++];
        if (end == 0) { pos += nameLen; return null; } // enregistrement nul = fin de liste
        var node = new Node { name = Encoding.ASCII.GetString(d, pos, nameLen) };
        pos += nameLen;

        for (long i = 0; i < nprops; i++)
        {
            char t = (char)d[pos++];
            switch (t)
            {
                case 'Y': node.props.Add((long)BitConverter.ToInt16(d, pos)); pos += 2; break;
                case 'C': node.props.Add(d[pos] != 0); pos += 1; break;
                case 'I': node.props.Add((long)BitConverter.ToInt32(d, pos)); pos += 4; break;
                case 'F': node.props.Add((double)BitConverter.ToSingle(d, pos)); pos += 4; break;
                case 'D': node.props.Add(BitConverter.ToDouble(d, pos)); pos += 8; break;
                case 'L': node.props.Add(BitConverter.ToInt64(d, pos)); pos += 8; break;
                case 'S':
                {
                    int len = (int)BitConverter.ToUInt32(d, pos); pos += 4;
                    node.props.Add(Encoding.UTF8.GetString(d, pos, len)); pos += len;
                    break;
                }
                case 'R':
                {
                    int len = (int)BitConverter.ToUInt32(d, pos); pos += 4;
                    var b = new byte[len]; Buffer.BlockCopy(d, pos, b, 0, len); pos += len;
                    node.props.Add(b);
                    break;
                }
                default: // tableaux (f d l i b) : longueur, encodage, taille compressée — ignorés
                {
                    int len = (int)BitConverter.ToUInt32(d, pos + 8);
                    pos += 12 + len;
                    node.props.Add(null);
                    break;
                }
            }
        }

        while (pos < end)
        {
            var c = ReadNode(d, ref pos, wide);
            if (c == null) break;
            node.children.Add(c);
        }
        pos = (int)end;
        return node;
    }

    public static long AsLong(object o) => o is long l ? l : o is double dd ? (long)dd : 0;

    /// <summary>« Book\0Material » → « Book ».</summary>
    public static string CleanName(string s)
    {
        if (s == null) return "";
        int i = s.IndexOf('\0');
        return i >= 0 ? s.Substring(0, i) : s;
    }

    public static string ChildString(Node n, string childName) =>
        n?.children.FirstOrDefault(c => c.name == childName && c.props.Count > 0 && c.props[0] is string)?.props[0] as string;

    public static byte[] ChildBytes(Node n, string childName) =>
        n?.children.FirstOrDefault(c => c.name == childName && c.props.Count > 0 && c.props[0] is byte[])?.props[0] as byte[];
}
