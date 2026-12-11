// Assets/Editor/Menu3DSceneSetup.cs
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using TMPro;

/// <summary>
/// Menu Tools/Menu 3D : installe la scène Blender du menu principal dans Unity.
///
/// Parcours prévu :
///   1. Exporter la scène Blender en FBX dans Assets/Models/Menu/ (voir Docs/Menu3D_Export_Blender.md).
///   2. Sélectionner le FBX dans le Project, puis « 1. Régler l'import du FBX » : active l'import de
///      la caméra et des lumières, la conversion d'axes, les matériaux URP.
///   3. « 2. Créer la scène MainMenu3D » : copie MainMenu.unity (MenuUI, panneau Options, EventSystem)
///      en MainMenu3D.unity et l'ouvre.
///   4. « 3. Installer le décor dans la scène ouverte » : instancie le FBX, en fait la caméra
///      principale, pose colliders + MenuBookmark sur les 4 planes, ajoute le contrôleur et un
///      Volume de post-process, masque le fond / titre / boutons 2D du Canvas.
/// Chaque étape est rejouable ; la 3 propose de remplacer un décor déjà installé.
/// </summary>
public static class Menu3DSceneSetup
{
    const string SourceScenePath = "Assets/Scenes/MainMenu.unity";
    const string TargetScenePath = "Assets/Scenes/MainMenu3D.unity";
    internal const string ModelsFolder = "Assets/Models/Menu";
    const string ProfilePath = "Assets/Settings/Menu3D_PostProcess.asset";
    const string GameProfilePath = "Assets/Settings/Game_PostProcess.asset"; // profil propre à la scène de jeu
    const string GameVolumeName = "Game Post-Process";
    const string DecorRootName = "MenuDecor3D";
    const string VolumeName = "Menu3D Post-Process";
    const string CameraName = "Main Camera 3D";

    // Mots-clés (minuscules, sans accent) reconnus dans le nom des objets Blender pour chaque action.
    // Les planes de la scène Blender s'appellent btn1..btn4, dans l'ordre du menu :
    // 1 Tutoriel, 2 Nouvelle partie, 3 Options, 4 Quitter. Les autres mots-clés restent
    // acceptés si les objets sont renommés plus tard.
    static readonly (MenuBookmarkAction action, string[] keys)[] BookmarkKeys =
    {
        (MenuBookmarkAction.Tutorial, new[] { "btn1", "tuto", "tutorial", "tutoriel" }),
        (MenuBookmarkAction.NewGame,  new[] { "btn2", "nouvelle", "newgame", "new_game", "new game", "partie", "jouer", "play", "start" }),
        (MenuBookmarkAction.Options,  new[] { "btn3", "option", "reglage", "settings", "param" }),
        (MenuBookmarkAction.Quit,     new[] { "btn4", "quit", "exit", "sortir" }),
    };

    // Enfants du Canvas 2D devenus inutiles quand le décor 3D prend le relais.
    static readonly string[] CanvasChildrenToHide = { "Background", "MenuButtons", "TitleMenu" };

    // ------------------------------------------------------------------ 1. IMPORT DU FBX

    [MenuItem("Tools/Menu 3D/1. Régler l'import du FBX sélectionné")]
    public static void ConfigureModelImport()
    {
        var importer = FindModelImporter(out string path);
        if (importer == null)
        {
            EditorUtility.DisplayDialog("Menu 3D",
                $"Sélectionne le FBX du menu dans le Project (ou dépose-le dans {ModelsFolder}/).", "OK");
            return;
        }

        importer.importCameras = true;          // la caméra Blender devient la caméra du menu
        importer.importLights = true;           // les lampes Blender arrivent comme Lights Unity
        importer.bakeAxisConversion = true;     // pas de rotation -89.98° sur la racine
        importer.useFileScale = true;           // 1 m Blender = 1 unité Unity (export « Apply Unit »)
        importer.importAnimation = true;        // animations de la main squelette
        importer.animationType = ModelImporterAnimationType.Generic;
        importer.materialImportMode = ModelImporterMaterialImportMode.ImportViaMaterialDescription; // matériaux URP Lit
        importer.materialLocation = ModelImporterMaterialLocation.InPrefab;
        importer.materialSearch = ModelImporterMaterialSearch.RecursiveUp;
        importer.addCollider = false;           // les colliders sont posés seulement sur les marque-pages

        importer.SaveAndReimport();
        Debug.Log($"[Menu 3D] Import réglé pour {path} (caméra, lumières, axes, matériaux URP).");
    }

    // ------------------------------------------------------------------ 2. SCÈNE

    [MenuItem("Tools/Menu 3D/2. Créer la scène MainMenu3D (copie de MainMenu)")]
    public static void CreateScene()
    {
        if (!File.Exists(SourceScenePath))
        {
            EditorUtility.DisplayDialog("Menu 3D", $"Scène source introuvable : {SourceScenePath}", "OK");
            return;
        }
        if (File.Exists(TargetScenePath))
        {
            if (!EditorUtility.DisplayDialog("Menu 3D",
                    $"{TargetScenePath} existe déjà. La remplacer par une copie fraîche de MainMenu ?",
                    "Remplacer", "Annuler"))
                return;
            AssetDatabase.DeleteAsset(TargetScenePath);
        }
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        AssetDatabase.CopyAsset(SourceScenePath, TargetScenePath);
        AssetDatabase.Refresh();
        EditorSceneManager.OpenScene(TargetScenePath, OpenSceneMode.Single);
        AddToBuildSettings(TargetScenePath);
        Debug.Log($"[Menu 3D] Scène créée : {TargetScenePath}. Lance maintenant « 3. Installer le décor ».");
    }

    // ------------------------------------------------------------------ 3. DÉCOR

    [MenuItem("Tools/Menu 3D/3. Installer le décor dans la scène ouverte")]
    public static void InstallDecor()
    {
        var scene = SceneManager.GetActiveScene();
        var model = FindModelAsset(out string modelPath);
        if (model == null)
        {
            EditorUtility.DisplayDialog("Menu 3D",
                $"Aucun FBX trouvé. Sélectionne-le dans le Project ou dépose-le dans {ModelsFolder}/.", "OK");
            return;
        }

        var menuUI = Object.FindFirstObjectByType<MenuUI>();
        if (!menuUI)
        {
            EditorUtility.DisplayDialog("Menu 3D",
                "Pas de MenuUI dans la scène ouverte. Ouvre MainMenu3D (étape 2) avant d'installer le décor.", "OK");
            return;
        }

        // Décor déjà en place ? On le retire pour repartir propre (annulable via Undo).
        var existing = GameObject.Find(DecorRootName);
        if (existing)
        {
            if (!EditorUtility.DisplayDialog("Menu 3D",
                    $"Un « {DecorRootName} » est déjà présent. Le remplacer par une nouvelle instance de {Path.GetFileName(modelPath)} ?",
                    "Remplacer", "Annuler"))
                return;
            Undo.DestroyObjectImmediate(existing);
            var oldCtrl = Object.FindFirstObjectByType<Menu3DController>();
            if (oldCtrl) Undo.DestroyObjectImmediate(oldCtrl.gameObject);
            var oldVol = GameObject.Find(VolumeName);
            if (oldVol) Undo.DestroyObjectImmediate(oldVol);
        }
        // Caméra de secours d'une installation précédente (créée à la racine quand le FBX
        // n'avait pas encore de caméra importée) : on la retire aussi.
        foreach (var go in scene.GetRootGameObjects())
            if (go && go.name == CameraName) Undo.DestroyObjectImmediate(go);

        Undo.IncrementCurrentGroup();
        int undoGroup = Undo.GetCurrentGroup();
        Undo.SetCurrentGroupName("Installer le décor du menu 3D");

        // --- Instance du FBX
        var root = new GameObject(DecorRootName);
        Undo.RegisterCreatedObjectUndo(root, "Décor 3D");
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(model, scene);
        Undo.RegisterCreatedObjectUndo(instance, "Décor 3D");
        Undo.SetTransformParent(instance.transform, root.transform, "Décor 3D");

        // --- Caméra
        var cam = SetupCamera(instance);

        // --- Lumières & ambiance
        SetupLighting(instance, root);

        // --- Marque-pages
        var found = SetupBookmarks(instance);
        SetupLabels(instance, cam);

        // --- Contrôleur
        var ctrlGo = new GameObject("Menu3D");
        Undo.RegisterCreatedObjectUndo(ctrlGo, "Décor 3D");
        var ctrl = ctrlGo.AddComponent<Menu3DController>();
        ctrl.menuCamera = cam;
        ctrl.menuUI = menuUI;

        // --- Post-process
        SetupVolume();

        // --- Canvas 2D : on ne garde que le panneau Options et le texte de version ; le rendu 3D
        //     est affiché en fond du Canvas et l'ensemble passe dans le post-process (caméra UI).
        HideCanvas2D();
        SetupUiComposite(cam);

        Undo.CollapseUndoOperations(undoGroup);
        EditorSceneManager.MarkSceneDirty(scene);
        EditorSceneManager.SaveScene(scene);
        Selection.activeGameObject = root;

        var missing = System.Enum.GetValues(typeof(MenuBookmarkAction)).Cast<MenuBookmarkAction>()
            .Where(a => !found.Contains(a)).ToList();
        string report = $"[Menu 3D] Décor installé dans {scene.name}.\n" +
                        $"Marque-pages trouvés : {string.Join(", ", found)}" +
                        (missing.Count > 0
                            ? $"\nNON trouvés (ajoute MenuBookmark + BoxCollider à la main, ou renomme les planes dans Blender) : {string.Join(", ", missing)}"
                            : "");
        Debug.Log(report);
        if (missing.Count > 0) EditorUtility.DisplayDialog("Menu 3D", report, "OK");
    }

    // ------------------------------------------------------------------ CAMÉRA

    static Camera SetupCamera(GameObject instance)
    {
        var imported = instance.GetComponentInChildren<Camera>(true);
        var oldMain = Camera.main;

        GameObject camGo;
        if (imported)
        {
            // Enfant du nœud caméra Blender : si tu ré-exportes avec une caméra déplacée, Unity suit.
            camGo = new GameObject(CameraName);
            Undo.RegisterCreatedObjectUndo(camGo, "Caméra 3D");
            Undo.SetTransformParent(camGo.transform, imported.transform, "Caméra 3D");
            camGo.transform.localPosition = Vector3.zero;
            camGo.transform.localRotation = Quaternion.identity;
            camGo.transform.localScale = Vector3.one;
            Undo.RecordObject(imported, "Caméra 3D");
            imported.enabled = false; // on garde le nœud pour la pose, pas le rendu
        }
        else
        {
            Debug.LogWarning("[Menu 3D] Aucune caméra dans le FBX (export sans caméra, ou import « Cameras » désactivé). " +
                             "Une caméra est créée à la racine : place-la à la main.");
            camGo = new GameObject(CameraName);
            Undo.RegisterCreatedObjectUndo(camGo, "Caméra 3D");
            camGo.transform.position = new Vector3(0f, 1.5f, -4f);
        }

        var cam = camGo.AddComponent<Camera>();
        camGo.AddComponent<AudioListener>();
        camGo.tag = "MainCamera";

        if (imported)
        {
            cam.usePhysicalProperties = imported.usePhysicalProperties;
            cam.fieldOfView = imported.fieldOfView;
            cam.focalLength = imported.focalLength;
            cam.sensorSize = imported.sensorSize;
            cam.lensShift = imported.lensShift;
            cam.nearClipPlane = Mathf.Max(0.01f, imported.nearClipPlane);
            cam.farClipPlane = imported.farClipPlane;
        }
        // Blender « Sensor Fit: Auto » sur un rendu paysage = ajustement horizontal.
        cam.gateFit = Camera.GateFitMode.Horizontal;
        cam.orthographic = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Color.black;
        cam.allowHDR = true;
        cam.depth = 0;

        var data = cam.GetUniversalAdditionalCameraData();
        data.renderType = CameraRenderType.Base;
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
        data.volumeLayerMask = 1 << 0; // Default
        int idx = Find3DRendererIndex();
        if (idx >= 0) data.SetRenderer(idx);

        // L'ancienne caméra 2D (orthographique, avec son AudioListener) est mise de côté.
        if (oldMain && oldMain != cam && oldMain.transform.parent == null)
        {
            Undo.RecordObject(oldMain.gameObject, "Caméra 3D");
            oldMain.gameObject.SetActive(false);
        }
        return cam;
    }

    /// <summary>Index, dans l'asset URP actif, du premier renderer 3D (UniversalRendererData).</summary>
    static int Find3DRendererIndex()
    {
        var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (!rp) return -1;
        var so = new SerializedObject(rp);
        var list = so.FindProperty("m_RendererDataList");
        if (list == null) return -1;
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).objectReferenceValue is UniversalRendererData) return i;
        return -1;
    }

    // ------------------------------------------------------------------ LUMIÈRES

    // Blender exporte la puissance (W) x100 dans le FBX et Unity divise par 100 à l'import :
    // l'intensité importée vaut donc les watts Blender, ce qui est 40 fois trop fort en unités
    // Unity. Conversion utilisée (irradiance équivalente à Cycles, Lambert sans le 1/pi d'URP) :
    //   Point / Spot : W / (4 pi^2)     Sun : W/m^2 / pi     Area : W / pi^2 (convertie en Spot)
    const float PointFactor = 1f / (4f * Mathf.PI * Mathf.PI);
    const float AreaFactor = 1f / (Mathf.PI * Mathf.PI);
    const float SunFactor = 1f / Mathf.PI;

    static void SetupLighting(GameObject instance, GameObject root)
    {
        var rig = GetOrAdd<Menu3DLighting>(root);
        var lights = instance.GetComponentsInChildren<Light>(true);

        if (lights.Length == 0)
        {
            Debug.LogWarning("[Menu 3D] Aucune lumière dans le FBX : ajout d'une Directional Light de secours.");
            var go = new GameObject("Directional Light (secours)");
            Undo.RegisterCreatedObjectUndo(go, "Lumière");
            go.transform.SetParent(root.transform, false);
            go.transform.rotation = Quaternion.Euler(45f, -30f, 0f);
            var l = go.AddComponent<Light>();
            l.type = LightType.Directional;
            l.shadows = LightShadows.Soft;
            rig.Register(l, 1.5f, "secours");
        }
        else
        {
            // Sécurité : si Unity n'a pas divisé par 100, les valeurs sont énormes.
            float toWatts = lights.Max(l => l.intensity) > 300f ? 0.01f : 1f;

            // Portée commune : de quoi couvrir tout le décor (les lampes Blender n'ont pas de portée).
            var bounds = new Bounds(instance.transform.position, Vector3.zero);
            foreach (var r in instance.GetComponentsInChildren<Renderer>()) bounds.Encapsulate(r.bounds);
            float range = Mathf.Clamp(bounds.size.magnitude * 1.5f, 5f, 60f);

            // Ombres seulement sur les deux lampes les plus fortes : chaque point light avec ombres coûte
            // 6 cartes dans l'atlas, et URP les rétrécit toutes quand il est plein.
            var shadowCasters = new HashSet<Light>(lights.OrderByDescending(l => l.intensity).Take(2));

            var lines = new List<string>();
            foreach (var l in lights)
            {
                Undo.RecordObject(l, "Lumière");
                float watts = l.intensity * toWatts;
                float unity;
                string kind;
                switch (l.type)
                {
                    case LightType.Directional:
                        unity = watts * SunFactor; kind = "Sun"; break;
                    case LightType.Rectangle:
                    case LightType.Disc:
                        // Les Area lights n'existent pas en temps réel dans URP : Spot large et doux.
                        l.type = LightType.Spot;
                        l.spotAngle = 120f;
                        l.innerSpotAngle = 60f;
                        unity = watts * AreaFactor; kind = "Area -> Spot"; break;
                    default:
                        unity = watts * PointFactor; kind = l.type.ToString(); break;
                }
                l.range = range;
                l.shadows = shadowCasters.Contains(l) ? LightShadows.Soft : LightShadows.None;
                l.shadowStrength = 0.9f;
                l.shadowBias = 0.02f;
                l.shadowNormalBias = 0.3f;
                rig.Register(l, unity, $"{kind} {watts:0.#} W");
                lines.Add($"  · {l.name} : {kind} {watts:0.#} W  ->  intensité {unity:0.###}, portée {range:0.#}");
            }
            rig.Apply();
            Debug.Log("[Menu 3D] Lampes converties (règle l'ensemble avec « Exposure EV » sur " + DecorRootName + ") :\n"
                      + string.Join("\n", lines));
        }

        // Ambiance sombre et neutre : c'est aux lampes de dessiner la scène, comme dans Blender.
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.06f, 0.06f, 0.08f);
        RenderSettings.fog = false;
    }

    // ------------------------------------------------------------------ MARQUE-PAGES

    static HashSet<MenuBookmarkAction> SetupBookmarks(GameObject instance)
    {
        var found = new HashSet<MenuBookmarkAction>();
        foreach (var mf in instance.GetComponentsInChildren<MeshFilter>(true))
        {
            if (!TryMatchAction(mf.name, out var action) || found.Contains(action)) continue;
            var go = mf.gameObject;

            if (!go.GetComponent<BoxCollider>()) Undo.AddComponent<BoxCollider>(go);
            var box = MenuBookmark.FitCollider(go);   // calé sur le mesh, épaisseur minimale
            if (box) EditorUtility.SetDirty(box);

            var bm = GetOrAdd<MenuBookmark>(go);
            Undo.RecordObject(bm, "Marque-page");
            bm.action = action;
            // Le marque-page se soulève le long de l'axe le plus fin du mesh, c'est-à-dire sa normale.
            var mesh = mf.sharedMesh;
            bm.liftDirection = ThinnestAxis(mesh ? mesh.bounds.size : Vector3.one);
            found.Add(action);
        }
        return found;
    }

    // ------------------------------------------------------------------ 4. VÉRIFIER / RÉPARER

    [MenuItem("Tools/Menu 3D/4. Vérifier et réparer (contrôleur, marque-pages, colliders)")]
    public static void Repair()
    {
        var scene = SceneManager.GetActiveScene();
        var decor = GameObject.Find(DecorRootName);
        if (!decor)
        {
            EditorUtility.DisplayDialog("Menu 3D", $"Pas de « {DecorRootName} » dans la scène ouverte : lance d'abord l'étape 3.", "OK");
            return;
        }
        var report = new List<string>();
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Réparer le menu 3D");

        // --- Caméra : celle de l'étape 3, sinon Camera.main.
        var cam = FindMenuCamera();
        report.Add(cam ? $"Caméra : {cam.name}" : "Caméra : AUCUNE (relance l'étape 3)");

        // --- MenuUI / EventSystem
        var menuUI = Object.FindFirstObjectByType<MenuUI>();
        report.Add(menuUI ? "MenuUI : présent" : "MenuUI : ABSENT — les clics n'auront aucun effet");
        if (!Object.FindFirstObjectByType<UnityEngine.EventSystems.EventSystem>())
            report.Add("EventSystem : ABSENT — le panneau Options ne sera pas cliquable");

        // --- Contrôleur : sans lui, aucun rayon n'est lancé.
        var ctrl = Object.FindFirstObjectByType<Menu3DController>();
        if (!ctrl)
        {
            var go = new GameObject("Menu3D");
            Undo.RegisterCreatedObjectUndo(go, "Contrôleur");
            ctrl = go.AddComponent<Menu3DController>();
            report.Add("Menu3DController : manquant → recréé (objet « Menu3D »)");
        }
        else report.Add("Menu3DController : présent");
        Undo.RecordObject(ctrl, "Contrôleur");
        if (!ctrl.menuCamera) ctrl.menuCamera = cam;
        if (!ctrl.menuUI) ctrl.menuUI = menuUI;

        // --- Post-process
        if (!GameObject.Find(VolumeName)) { SetupVolume(); report.Add("Volume post-process : manquant → recréé"); }

        // --- Rendu 3D en fond du Canvas 2D + caméra UI (post-process sur l'ensemble)
        if (cam) report.Add(SetupUiComposite(cam) ? "Fond 3D + caméra UI : en place" : "Fond 3D : PAS de Canvas racine dans la scène");

        // --- Marque-pages sur btn1..btn4 (colliders recalés au passage)
        var found = SetupBookmarks(decor);
        var missing = System.Enum.GetValues(typeof(MenuBookmarkAction)).Cast<MenuBookmarkAction>().Where(a => !found.Contains(a)).ToList();
        report.Add($"Marque-pages reconnus dans le décor : {string.Join(", ", found)}" + (missing.Count > 0 ? $" — MANQUANTS : {string.Join(", ", missing)}" : ""));
        int labels = SetupLabels(decor, cam);
        report.Add($"Libellés posés/recalés : {labels}");

        // --- Marque-pages orphelins (sans mesh) : inutiles, mais on laisse le choix.
        foreach (var bm in Object.FindObjectsByType<MenuBookmark>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (bm.GetComponentInChildren<Renderer>(true)) continue;
            if (EditorUtility.DisplayDialog("Menu 3D",
                    $"« {bm.name} » porte un MenuBookmark mais aucun mesh : il ne peut être ni vu ni cliqué. Le supprimer ?",
                    "Supprimer", "Garder"))
            {
                Undo.DestroyObjectImmediate(bm.gameObject);
                report.Add($"Objet orphelin « {bm.name} » supprimé");
            }
            else report.Add($"Objet orphelin « {bm.name} » conservé (inactif)");
        }

        // --- Test de visée : un rayon de la caméra vers chaque marque-page doit le toucher lui, et pas autre chose.
        Physics.SyncTransforms();
        foreach (var bm in Object.FindObjectsByType<MenuBookmark>(FindObjectsSortMode.None))
        {
            var col = bm.GetComponent<Collider>();
            if (!col) { report.Add($"  ✗ {bm.name} ({bm.action}) : pas de collider"); continue; }
            if (!cam) continue;
            var target = col.bounds.center;
            var dir = target - cam.transform.position;
            var vp = cam.WorldToViewportPoint(target);
            bool onScreen = vp.z > 0 && vp.x > 0 && vp.x < 1 && vp.y > 0 && vp.y < 1;
            if (Physics.Raycast(cam.transform.position, dir.normalized, out var hit, dir.magnitude + 1f, ctrl.raycastMask, QueryTriggerInteraction.Collide))
            {
                bool self = hit.collider.GetComponentInParent<MenuBookmark>() == bm;
                report.Add(self
                    ? $"  ✓ {bm.name} ({bm.action}) : touché{(onScreen ? "" : " — mais HORS CHAMP de la caméra")}"
                    : $"  ✗ {bm.name} ({bm.action}) : masqué par « {hit.collider.name} » (retire ce collider ou déplace le marque-page)");
            }
            else report.Add($"  ✗ {bm.name} ({bm.action}) : le rayon ne le touche pas (collider trop fin ? objet inactif ?)");
        }

        EditorSceneManager.MarkSceneDirty(scene);
        string text = string.Join("\n", report);
        Debug.Log("[Menu 3D] Vérification :\n" + text);
        EditorUtility.DisplayDialog("Menu 3D — vérification", text, "OK");
    }

    // ------------------------------------------------------------------ LIBELLÉS

    const string LabelObjectName = "Label";
    const string LabelFontGuid = "ed292c379812a6842ad876d748bc0902"; // IM Fell DW Pica, la police du menu 2D
    const float LabelUnit = 0.001f;   // 1 unité du texte = 1 mm monde : le rect se compte en millimètres
    const float LabelInset = 0.88f;   // part de la plane occupée par le texte (marge sur les bords)
    const float LabelLift = 0.0015f;  // décollement au-dessus de la plane, contre le z-fighting

    static readonly Dictionary<MenuBookmarkAction, string> LabelTexts = new Dictionary<MenuBookmarkAction, string>
    {
        { MenuBookmarkAction.Tutorial, "Tutoriel" },
        { MenuBookmarkAction.NewGame,  "Nouvelle partie" },
        { MenuBookmarkAction.Options,  "Options" },
        { MenuBookmarkAction.Quit,     "Quitter" },
    };

    [MenuItem("Tools/Menu 3D/5. Recréer les libellés des boutons")]
    public static void RebuildLabels()
    {
        var decor = GameObject.Find(DecorRootName);
        if (!decor) { EditorUtility.DisplayDialog("Menu 3D", $"Pas de « {DecorRootName} » dans la scène ouverte.", "OK"); return; }
        var cam = FindMenuCamera();
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Libellés du menu 3D");
        foreach (var bm in decor.GetComponentsInChildren<MenuBookmark>(true))
        {
            var old = bm.transform.Find(LabelObjectName);
            if (old) Undo.DestroyObjectImmediate(old.gameObject);
        }
        int n = SetupLabels(decor, cam);
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        Debug.Log($"[Menu 3D] {n} libellé(s) recréé(s).");
    }

    /// <summary>
    /// Pose (ou recale) un TextMeshPro 3D sur chaque marque-page. Le texte est couché dans le plan de
    /// la plane, aligné sur son grand axe, tourné vers la caméra et lisible de gauche à droite depuis
    /// elle. L'échelle non uniforme des btn (11 × 1.8 × 3) est compensée pour ne pas étirer les lettres.
    /// Un libellé existant garde sa police et ses couleurs : seuls le placement et le texte sont refaits.
    /// </summary>
    static int SetupLabels(GameObject decor, Camera cam)
    {
        var font = AssetDatabase.LoadAssetAtPath<TMP_FontAsset>(AssetDatabase.GUIDToAssetPath(LabelFontGuid));
        if (!font) font = TMP_Settings.defaultFontAsset;
        int count = 0;
        foreach (var bm in decor.GetComponentsInChildren<MenuBookmark>(true))
        {
            var mf = bm.GetComponent<MeshFilter>();
            if (!mf || !mf.sharedMesh) continue;

            // --- Axes de la plane, dans son repère local
            var size = mf.sharedMesh.bounds.size;
            var ls = bm.transform.lossyScale;
            var world = new Vector3(size.x * Mathf.Abs(ls.x), size.y * Mathf.Abs(ls.y), size.z * Mathf.Abs(ls.z));
            int n = ArgMin(world), l = ArgMax(world), o = 3 - n - l;
            if (n == l) continue; // mesh dégénéré
            Vector3 eN = Axis(n), eL = Axis(l);

            // Normale vers la caméra, grand axe vers la droite de l'écran.
            var center = bm.transform.TransformPoint(mf.sharedMesh.bounds.center);
            if (cam)
            {
                if (Vector3.Dot(bm.transform.TransformDirection(eN), cam.transform.position - center) < 0f) eN = -eN;
                if (Vector3.Dot(bm.transform.TransformDirection(eL), cam.transform.right) < 0f) eL = -eL;
            }
            var forward = -eN;                          // le texte regarde à l'opposé de la caméra (face lisible vers elle)
            var up = Vector3.Cross(forward, eL);        // up = forward × right (repère main gauche)

            // --- Objet libellé
            var t = bm.transform.Find(LabelObjectName);
            bool created = !t;
            if (created)
            {
                var go = new GameObject(LabelObjectName, typeof(RectTransform));
                Undo.RegisterCreatedObjectUndo(go, "Libellé");
                go.transform.SetParent(bm.transform, false);
                t = go.transform;
            }
            var tmp = GetOrAdd<TextMeshPro>(t.gameObject);
            int keepLayer = LayerMask.NameToLayer(KeepColorLayerName);
            if (keepLayer >= 0) t.gameObject.layer = keepLayer; // garde sa couleur dans le N&B du compositing
            Undo.RecordObject(t, "Libellé");
            Undo.RecordObject(tmp, "Libellé");
            Undo.RecordObject(bm, "Libellé");

            t.localRotation = Quaternion.LookRotation(forward, up);
            t.localPosition = mf.sharedMesh.bounds.center + eN * (LabelLift / Mathf.Max(Mathf.Abs(ls[n]), 1e-4f));
            // Échelle : x du texte ↔ grand axe, y ↔ petit axe, z ↔ normale ; on annule l'échelle du parent.
            t.localScale = new Vector3(LabelUnit / Mathf.Max(Mathf.Abs(ls[l]), 1e-4f),
                                       LabelUnit / Mathf.Max(Mathf.Abs(ls[o]), 1e-4f),
                                       LabelUnit / Mathf.Max(Mathf.Abs(ls[n]), 1e-4f));
            var rect = (RectTransform)t;
            rect.sizeDelta = new Vector2(world[l] * LabelInset / LabelUnit, world[o] * LabelInset / LabelUnit);
            rect.pivot = new Vector2(0.5f, 0.5f);

            // --- Texte
            if (created)
            {
                if (font) tmp.font = font;
                tmp.color = bm.labelColor;
                tmp.fontStyle = FontStyles.Normal;
                var mr = t.GetComponent<MeshRenderer>();
                if (mr) { mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false; }
            }
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.enableAutoSizing = true;
            tmp.fontSizeMin = 1f;
            tmp.fontSizeMax = 2000f;
            tmp.margin = Vector4.zero;

            if (string.IsNullOrEmpty(bm.labelText) && LabelTexts.TryGetValue(bm.action, out var text)) bm.labelText = text;
            bm.label = tmp;
            bm.ApplyLabel();
            tmp.ForceMeshUpdate();
            EditorUtility.SetDirty(tmp);
            EditorUtility.SetDirty(bm);
            count++;
        }
        return count;
    }

    static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;
    static int ArgMin(Vector3 v) => v.x <= v.y && v.x <= v.z ? 0 : v.y <= v.z ? 1 : 2;
    static int ArgMax(Vector3 v) => v.x >= v.y && v.x >= v.z ? 0 : v.y >= v.z ? 1 : 2;

    static bool TryMatchAction(string objectName, out MenuBookmarkAction action)
    {
        string n = Normalize(objectName);
        foreach (var (a, keys) in BookmarkKeys)
            if (keys.Any(k => n.Contains(k))) { action = a; return true; }
        action = default;
        return false;
    }

    static string Normalize(string s)
    {
        var d = s.ToLowerInvariant().Normalize(System.Text.NormalizationForm.FormD);
        var sb = new System.Text.StringBuilder();
        foreach (char c in d)
            if (System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString();
    }

    static Vector3 ThinnestAxis(Vector3 size)
    {
        if (size.y <= size.x && size.y <= size.z) return Vector3.up;
        if (size.z <= size.x) return Vector3.forward;
        return Vector3.right;
    }

    // ------------------------------------------------------------------ POST-PROCESS

    static void SetupVolume()
    {
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (!profile)
        {
            profile = ScriptableObject.CreateInstance<VolumeProfile>();
            Directory.CreateDirectory(Path.GetDirectoryName(ProfilePath));
            AssetDatabase.CreateAsset(profile, ProfilePath);

            // Équivalents URP des nœuds habituels du compositeur Blender. Seul le tonemapping
            // est actif : les autres attendent les réglages de ton compositing.
            var tone = AddOverride<Tonemapping>(profile, true);
            tone.mode.Override(TonemappingMode.Neutral);
            AddOverride<Bloom>(profile, false).intensity.Override(0.3f);              // Glare (Bloom / Fog Glow)
            AddOverride<Vignette>(profile, false).intensity.Override(0.3f);           // Vignette
            AddOverride<ColorAdjustments>(profile, false);                            // Color Balance / Hue Saturation / Exposure
            AddOverride<ColorCurves>(profile, false);                                 // RGB Curves
            AddOverride<FilmGrain>(profile, false);                                   // Grain
            AddOverride<LensDistortion>(profile, false);                              // Lens Distortion
            AddOverride<ChromaticAberration>(profile, false);                         // Dispersion
            AddOverride<DepthOfField>(profile, false);                                // Defocus
            EditorUtility.SetDirty(profile);
            AssetDatabase.SaveAssets();
        }

        var go = new GameObject(VolumeName);
        Undo.RegisterCreatedObjectUndo(go, "Post-process");
        go.layer = 0;
        var vol = go.AddComponent<Volume>();
        vol.isGlobal = true;
        vol.weight = 1f;
        vol.sharedProfile = profile;
    }

    // Valeurs de référence des deux chaînes. Tout est coché (Override) : chaque profil est autonome.
    //   Menu 3D : tonemapping Neutral, rouge seul (libellés + UI_Couleur), contraste 7, aberration 0.9.
    //   Jeu     : pas de tonemapping, rouge/jaune/bleu/vert partout, luminosité 0.3, aberration 0.3.
    static void ApplyCommonCompositingValues(BlenderCompositing c)
    {
        c.enabled.Override(true);
        c.grayscale.Override(true);
        c.keepColor.Override(true);
        c.keepHueTolerance.Override(18f);
        c.keepSoftness.Override(12f);
        c.keepMinSaturation.Override(0.3f);
        c.ditherIntensity.Override(0.476f);
        c.pixelate.Override(2);
        c.pixelateFilter.Override(true);
        c.colorAmount.Override(17);
        c.chromaticAngle.Override(0f);
    }

    static void ApplyMenuCompositingValues(BlenderCompositing c)
    {
        ApplyCommonCompositingValues(c);
        c.keepSource.Override(KeepColorSource.TextLayer);
        c.keepColorCount.Override(1);
        c.keepColorValue.Override(new Color(0.890f, 0.298f, 0.298f)); // E34C4C
        c.brightness.Override(0f);
        c.contrast.Override(7f);
        c.chromaticOffset.Override(0.9f);
    }

    static void ApplyGameCompositingValues(BlenderCompositing c)
    {
        ApplyCommonCompositingValues(c);
        c.keepSource.Override(KeepColorSource.TextLayerOrHue);
        c.keepColorCount.Override(4);
        c.keepColorValue.Override(new Color(0.890f, 0.298f, 0.298f)); // E34C4C rouge
        c.keepColor2.Override(new Color(0.851f, 0.722f, 0.243f));     // D9B83E jaune
        c.keepColor3.Override(new Color(0.298f, 0.565f, 0.890f));     // 4C90E3 bleu
        c.keepColor4.Override(new Color(0.298f, 0.890f, 0.467f));     // 4CE377 vert
        c.brightness.Override(0.3f);
        c.contrast.Override(0f);
        c.chromaticOffset.Override(0.3f);
    }

    static T AddOverride<T>(VolumeProfile profile, bool active) where T : VolumeComponent
    {
        var c = profile.Add<T>(overrides: false);
        c.active = active;
        c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
        AssetDatabase.AddObjectToAsset(c, profile);
        return c;
    }

    // ------------------------------------------------------------------ 6. COMPOSITING

    const string CompositingShaderName = "Hidden/LHWD/BlenderCompositing";
    const string KeepColorLayerName = "MenuText";     // libellés 3D (vus par la caméra 3D) : gardent leur couleur dans le N&B
    const string KeepColorUiLayerName = "MenuTextUI"; // éléments 2D du sous-canvas UI_Couleur (vus par la caméra UI) : idem

    /// <summary>Index du calque, créé dans le TagManager s'il n'existe pas (premier emplacement libre à partir de 8).</summary>
    static int EnsureLayer(string layerName)
    {
        int existing = LayerMask.NameToLayer(layerName);
        if (existing >= 0) return existing;

        var tagManager = new SerializedObject(AssetDatabase.LoadAllAssetsAtPath("ProjectSettings/TagManager.asset")[0]);
        var layers = tagManager.FindProperty("layers");
        for (int i = 8; i < layers.arraySize; i++)
        {
            var slot = layers.GetArrayElementAtIndex(i);
            if (!string.IsNullOrEmpty(slot.stringValue)) continue;
            slot.stringValue = layerName;
            tagManager.ApplyModifiedProperties();
            Debug.Log($"[Menu 3D] Calque « {layerName} » créé (User Layer {i}).");
            return i;
        }
        Debug.LogWarning($"[Menu 3D] Aucun calque libre pour « {layerName} ».");
        return -1;
    }

    /// <summary>Masque des calques dont les objets gardent leur couleur (libellés 3D + UI_Couleur).</summary>
    static LayerMask KeepColorMask()
    {
        int a = EnsureLayer(KeepColorLayerName), b = EnsureLayer(KeepColorUiLayerName);
        return (a >= 0 ? 1 << a : 0) | (b >= 0 ? 1 << b : 0);
    }

    /// <summary>
    /// Installe la reproduction du compositeur Blender : la Renderer Feature sur chaque renderer 3D de
    /// l'asset URP (inerte tant qu'aucun Volume ne l'active) et l'override BlenderCompositing, activé
    /// avec les valeurs des nœuds Blender, dans le profil du menu.
    /// </summary>
    [MenuItem("Tools/Menu 3D/6. Installer le compositing (N&B, dither, aberration)")]
    public static void InstallCompositing()
    {
        var shader = Shader.Find(CompositingShaderName);
        if (!shader)
        {
            EditorUtility.DisplayDialog("Menu 3D", $"Shader « {CompositingShaderName} » introuvable (Assets/Shaders/BlenderCompositing.shader).", "OK");
            return;
        }

        // --- Renderer Feature sur les renderers 3D de l'asset URP actif
        var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (!rp) { EditorUtility.DisplayDialog("Menu 3D", "Aucun asset URP actif dans Graphics Settings.", "OK"); return; }
        int added = InstallFeatureOnRenderers(rp, shader, KeepColorMask());

        // Libellés déjà posés dans la scène ouverte, et sous-canvas « UI_Couleur » : sur leurs calques.
        int layer = LayerMask.NameToLayer(KeepColorLayerName);
        if (layer >= 0)
            foreach (var bm in Object.FindObjectsByType<MenuBookmark>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (bm.label && bm.label.gameObject.layer != layer)
                {
                    Undo.RecordObject(bm.label.gameObject, "Calque des libellés");
                    bm.label.gameObject.layer = layer;
                }
        foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            if (canvas.transform.parent == null) EnsureKeepColorUi(canvas);

        // --- Override dans le profil du menu
        var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(ProfilePath);
        if (!profile)
        {
            EditorUtility.DisplayDialog("Menu 3D", $"Profil {ProfilePath} introuvable : lance d'abord l'étape 3.", "OK");
            return;
        }
        bool created = !profile.TryGet(out BlenderCompositing comp);
        if (created) comp = AddOverride<BlenderCompositing>(profile, true);
        comp.active = true;
        comp.enabled.Override(true);
        if (created || EditorUtility.DisplayDialog("Menu 3D",
                "L'override « Compositing Blender » existe déjà dans le profil du menu. Réappliquer les valeurs de " +
                "référence du menu (N&B, rouge seul, contraste 7, aberration 0.9…) ? Tes retouches seraient écrasées.",
                "Réappliquer", "Garder mes valeurs"))
            ApplyMenuCompositingValues(comp);
        EditorUtility.SetDirty(comp);
        EditorUtility.SetDirty(profile);
        AssetDatabase.SaveAssets();

        Debug.Log($"[Menu 3D] Compositing installé : feature ajoutée sur {added} renderer(s), override « Compositing Blender (menu) » actif dans {ProfilePath}.");
        EditorUtility.DisplayDialog("Menu 3D",
            "Compositing installé. Règle-le dans le Volume « Menu3D Post-Process » → Compositing Blender (menu) :\n" +
            "N&B, Bright/Contrast, Dithering (intensité, pixelisation, nombre de couleurs), aberration chromatique.", "OK");
    }

    /// <summary>Ajoute BlenderCompositingFeature au renderer si absente (même mécanique que le bouton « Add Renderer Feature »).</summary>
    /// <summary>Pose la feature sur chaque renderer (2D comme 3D) de l'asset URP. Renvoie le nombre d'ajouts.</summary>
    static int InstallFeatureOnRenderers(UniversalRenderPipelineAsset rp, Shader shader, LayerMask keepMask)
    {
        var list = new SerializedObject(rp).FindProperty("m_RendererDataList");
        int added = 0;
        for (int i = 0; list != null && i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).objectReferenceValue is ScriptableRendererData data && AddFeature(data, shader, keepMask))
                added++;
        return added;
    }

    static bool AddFeature(ScriptableRendererData data, Shader shader, LayerMask mask)
    {
        var so = new SerializedObject(data);
        var features = so.FindProperty("m_RendererFeatures");
        var map = so.FindProperty("m_RendererFeatureMap");
        for (int i = 0; i < features.arraySize; i++)
            if (features.GetArrayElementAtIndex(i).objectReferenceValue is BlenderCompositingFeature existing)
            {
                bool dirty = false;
                if (!existing.shader) { existing.shader = shader; dirty = true; }
                if (existing.keepColorLayers != mask) { existing.keepColorLayers = mask; dirty = true; }
                if (dirty) { EditorUtility.SetDirty(existing); EditorUtility.SetDirty(data); existing.Create(); }
                return false;
            }

        var feature = ScriptableObject.CreateInstance<BlenderCompositingFeature>();
        feature.name = "Blender Compositing";
        feature.shader = shader;
        feature.keepColorLayers = mask;
        if (EditorUtility.IsPersistent(data)) AssetDatabase.AddObjectToAsset(feature, data);
        AssetDatabase.TryGetGUIDAndLocalFileIdentifier(feature, out _, out long localId);

        features.arraySize++;
        features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = feature;
        map.arraySize++;
        map.GetArrayElementAtIndex(map.arraySize - 1).longValue = localId;
        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(data);
        return true;
    }

    // ------------------------------------------------------------------ 7. RENDU 3D EN FOND DE L'UI 2D

    const string UiCameraName = "Menu UI Camera";
    const string SceneImageName = "Scene3D";        // RawImage plein écran, au fond du Canvas, qui montre le rendu 3D
    const string KeepColorUiName = "UI_Couleur";    // sous-canvas dont le contenu garde sa couleur dans le N&B
    const float UiPlaneDistance = 100f;             // recul de la caméra UI par rapport au plan du Canvas (unités = pixels)
    const int UiLayer = 5;

    /// <summary>
    /// Le rendu de la caméra 3D devient une image plate au fond du Canvas 2D (même recette que le portrait
    /// adverse) : l'interface se compose dans son espace 2D habituel, par-dessus. Une caméra UI
    /// orthographique dessine le Canvas — cadrée sur son rect, 1 unité = 1 pixel, au même endroit qu'un
    /// Canvas Overlay — et applique post-process + compositing à l'ensemble (fond 3D + UI).
    /// </summary>
    [MenuItem("Tools/Menu 3D/7. Poser le rendu 3D en fond de l'interface 2D")]
    public static void SetupUiCompositeMenu()
    {
        var cam = FindMenuCamera();
        if (!cam) { EditorUtility.DisplayDialog("Menu 3D", "Pas de caméra du menu dans la scène ouverte (étape 3).", "OK"); return; }
        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Rendu 3D en fond de l'UI");
        bool ok = SetupUiComposite(cam);
        EditorSceneManager.MarkSceneDirty(SceneManager.GetActiveScene());
        string msg = ok
            ? $"Le rendu 3D s'affiche dans « {SceneImageName} », au fond du Canvas. La caméra « {UiCameraName} » dessine l'UI et applique le post-process à tout.\n" +
              $"Les éléments 2D à garder en couleur vont sous « {KeepColorUiName} »."
            : "Aucun Canvas racine dans la scène : rien à faire.";
        Debug.Log("[Menu 3D] " + msg);
        EditorUtility.DisplayDialog("Menu 3D", msg, "OK");
    }

    /// <summary>La caméra du menu (« Main Camera 3D »), sinon Camera.main. Pas de « ?? » : les objets Unity absents ne sont pas null C#.</summary>
    static Camera FindMenuCamera()
    {
        var cam = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                        .FirstOrDefault(c => c.name == CameraName);
        return cam ? cam : Camera.main;
    }

    /// <summary>GetComponent, sinon AddComponent (avec Undo). Un composant manquant n'est pas null C# : on teste via l'opérateur Unity.</summary>
    static T GetOrAdd<T>(GameObject go) where T : Component
    {
        var c = go.GetComponent<T>();
        return c ? c : Undo.AddComponent<T>(go);
    }

    /// <summary>Installe (ou remet d'aplomb) caméra UI, Canvas, RawImage de fond et réglages de la caméra 3D. Faux s'il n'y a pas de Canvas racine.</summary>
    static bool SetupUiComposite(Camera cam3D)
    {
        var canvas = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                           .FirstOrDefault(c => c.transform.parent == null);
        if (!canvas) return false;

        int layerText = EnsureLayer(KeepColorLayerName);
        int layerUi = EnsureLayer(KeepColorUiLayerName);
        int uiMask = (1 << UiLayer) | (layerUi >= 0 ? 1 << layerUi : 0);
        int rendererIndex = Find3DRendererIndex();

        // --- Caméra UI : orthographique, à plat, cadrée sur le Canvas par Menu3DUiCamera.
        var uiGo = GameObject.Find(UiCameraName);
        if (!uiGo) { uiGo = new GameObject(UiCameraName); Undo.RegisterCreatedObjectUndo(uiGo, "Caméra UI"); }
        var uiCam = GetOrAdd<Camera>(uiGo);
        Undo.RecordObject(uiCam, "Caméra UI");
        uiCam.orthographic = true;
        uiCam.clearFlags = CameraClearFlags.SolidColor;
        uiCam.backgroundColor = Color.black;
        uiCam.cullingMask = uiMask;
        uiCam.depth = 1;                       // après la caméra 3D (depth 0) : sa RenderTexture est prête
        uiCam.allowHDR = true;
        // Tag MainCamera sur la caméra UI : la Scene view copie le Volume Layer Mask de Camera.main pour
        // choisir ses Volumes. S'il restait sur la caméra 3D (masque « Nothing »), la Scene view n'aurait
        // ni tonemapping ni compositing hors Play.
        if (!uiGo.CompareTag("MainCamera")) { Undo.RecordObject(uiGo, "Caméra UI"); uiGo.tag = "MainCamera"; }
        var uiData = uiCam.GetUniversalAdditionalCameraData();
        uiData.renderType = CameraRenderType.Base;
        uiData.renderPostProcessing = true;    // tonemapping + compositing sur fond 3D + UI
        uiData.antialiasing = AntialiasingMode.None;
        uiData.volumeLayerMask = 1 << 0;       // Default : le Volume du menu
        if (rendererIndex >= 0) uiData.SetRenderer(rendererIndex);
        var listener = uiGo.GetComponent<AudioListener>();
        if (listener) Undo.DestroyObjectImmediate(listener); // celui de la caméra 3D suffit
        var sync = GetOrAdd<Menu3DUiCamera>(uiGo);
        Undo.RecordObject(sync, "Caméra UI");
        sync.canvas = canvas;
        sync.planeDistance = UiPlaneDistance;

        // --- Canvas : dessiné par la caméra UI, au même endroit et à la même échelle qu'en Overlay.
        Undo.RecordObject(canvas, "Canvas");
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = uiCam;
        canvas.planeDistance = UiPlaneDistance;
        canvas.pixelPerfect = false;
        EditorUtility.SetDirty(canvas);
        sync.Sync();

        // --- RawImage de fond « Scene3D », premier enfant du Canvas, plein écran, sans raycast (sinon elle bloquerait les clics 3D).
        var imgT = canvas.transform.Find(SceneImageName);
        if (!imgT)
        {
            var go = new GameObject(SceneImageName, typeof(RectTransform), typeof(CanvasRenderer), typeof(UnityEngine.UI.RawImage));
            Undo.RegisterCreatedObjectUndo(go, "Fond 3D");
            go.transform.SetParent(canvas.transform, false);
            go.layer = UiLayer;
            imgT = go.transform;
        }
        imgT.SetAsFirstSibling();
        var rt = (RectTransform)imgT;
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        var img = imgT.GetComponent<UnityEngine.UI.RawImage>();
        Undo.RecordObject(img, "Fond 3D");
        img.raycastTarget = false;
        img.color = Color.white;

        // --- Caméra 3D : filme dans la RenderTexture, sans post-process (il vient après, sur l'UI), sans voir l'UI.
        Undo.RecordObject(cam3D, "Caméra 3D");
        cam3D.cullingMask = ~uiMask;
        cam3D.depth = 0;
        if (cam3D.CompareTag("MainCamera")) { Undo.RecordObject(cam3D.gameObject, "Caméra 3D"); cam3D.gameObject.tag = "Untagged"; }
        var data3D = cam3D.GetUniversalAdditionalCameraData();
        data3D.renderPostProcessing = false;
        data3D.antialiasing = AntialiasingMode.None;
        data3D.volumeLayerMask = 0;            // aucun Volume : pas de compositing ici
        var scene = GetOrAdd<Menu3DSceneCamera>(cam3D.gameObject);
        Undo.RecordObject(scene, "Caméra 3D");
        scene.target = img;
        scene.EnsureTextures();

        // --- Calques de couleur conservée : libellés 3D et sous-canvas UI_Couleur.
        if (layerText >= 0)
            foreach (var bm in Object.FindObjectsByType<MenuBookmark>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (bm.label && bm.label.gameObject.layer != layerText)
                {
                    Undo.RecordObject(bm.label.gameObject, "Calque des libellés");
                    bm.label.gameObject.layer = layerText;
                }
        EnsureKeepColorUi(canvas);

        var ctrl = Object.FindFirstObjectByType<Menu3DController>();
        if (ctrl && ctrl.menuCamera != cam3D) { Undo.RecordObject(ctrl, "Contrôleur"); ctrl.menuCamera = cam3D; }

        UpdateFeatureLayers(KeepColorMask());
        return true;
    }

    /// <summary>Met à jour « Keep Color Layers » des features déjà installées (sans en créer : c'est l'étape 6).</summary>
    static void UpdateFeatureLayers(LayerMask mask)
    {
        var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
        if (!rp) return;
        var list = new SerializedObject(rp).FindProperty("m_RendererDataList");
        for (int i = 0; list != null && i < list.arraySize; i++)
        {
            if (!(list.GetArrayElementAtIndex(i).objectReferenceValue is ScriptableRendererData data)) continue;
            foreach (var f in data.rendererFeatures)
                if (f is BlenderCompositingFeature feature && feature.keepColorLayers != mask)
                {
                    feature.keepColorLayers = mask;
                    EditorUtility.SetDirty(feature);
                    EditorUtility.SetDirty(data);
                    feature.Create();
                }
        }
    }

    /// <summary>Sous-canvas « UI_Couleur » plein écran sur le calque MenuTextUI, avec son propre GraphicRaycaster (sinon ses boutons ne cliquent plus).</summary>
    static void EnsureKeepColorUi(Canvas root)
    {
        int layer = LayerMask.NameToLayer(KeepColorUiLayerName);
        var t = root.transform.Find(KeepColorUiName);
        if (!t)
        {
            var go = new GameObject(KeepColorUiName, typeof(RectTransform), typeof(Canvas), typeof(UnityEngine.UI.GraphicRaycaster));
            Undo.RegisterCreatedObjectUndo(go, "UI couleur");
            go.transform.SetParent(root.transform, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero;
            rt.offsetMax = Vector2.zero;
            t = go.transform;
        }
        t.SetAsLastSibling(); // au-dessus du fond 3D et du reste de l'UI
        if (layer >= 0) SetLayerRecursively(t.gameObject, layer);
    }

    static void SetLayerRecursively(GameObject go, int layer)
    {
        if (go.layer != layer) { Undo.RecordObject(go, "Calque"); go.layer = layer; }
        foreach (Transform c in go.transform) SetLayerRecursively(c.gameObject, layer);
    }

    // ------------------------------------------------------------------ CANVAS 2D

    static void HideCanvas2D()
    {
        foreach (var canvas in Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None))
        {
            if (canvas.transform.parent != null) continue; // seulement le Canvas racine
            foreach (Transform child in canvas.transform)
            {
                if (!CanvasChildrenToHide.Contains(child.name)) continue;
                Undo.RecordObject(child.gameObject, "Canvas 2D");
                child.gameObject.SetActive(false);
            }
        }
    }

    // ------------------------------------------------------------------ UTILITAIRES

    internal static ModelImporter FindModelImporter(out string path)
    {
        FindModelAsset(out path);
        return string.IsNullOrEmpty(path) ? null : AssetImporter.GetAtPath(path) as ModelImporter;
    }

    /// <summary>Le FBX sélectionné dans le Project, sinon le premier trouvé dans Assets/Models/Menu.</summary>
    static GameObject FindModelAsset(out string path)
    {
        path = null;
        var sel = Selection.activeObject as GameObject;
        if (sel)
        {
            var p = AssetDatabase.GetAssetPath(sel);
            if (!string.IsNullOrEmpty(p) && AssetImporter.GetAtPath(p) is ModelImporter) { path = p; return sel; }
        }
        if (Directory.Exists(ModelsFolder))
        {
            var guid = AssetDatabase.FindAssets("t:Model", new[] { ModelsFolder }).FirstOrDefault();
            if (guid != null)
            {
                path = AssetDatabase.GUIDToAssetPath(guid);
                return AssetDatabase.LoadAssetAtPath<GameObject>(path);
            }
        }
        return null;
    }

    static void AddToBuildSettings(string scenePath)
    {
        var scenes = EditorBuildSettings.scenes.ToList();
        if (scenes.Any(s => s.path == scenePath)) return;
        scenes.Add(new EditorBuildSettingsScene(scenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    // ------------------------------------------------------------------ 8. POST-PROCESS DANS LA SCÈNE DE JEU

    /// <summary>
    /// Installe dans la scène ouverte (SampleScene…) exactement le post-process du menu : le même profil
    /// (Menu3D_PostProcess, partagé — une retouche vaut pour les deux scènes) dans un Volume global, et la
    /// caméra principale transformée en caméra UI (Menu3DUiCamera) qui dessine le Canvas avec post-process
    /// + compositing. Le Canvas passe en Screen Space – Camera au même endroit et à la même échelle qu'en
    /// Overlay ; le code du jeu utilise déjà canvas.worldCamera quand il n'est pas en Overlay.
    /// Les caméras des dés et du portrait (post-process désactivé) ne sont pas touchées.
    /// </summary>
    [MenuItem("Tools/Menu 3D/8. Installer le post-process du jeu dans la scène ouverte")]
    public static void InstallGamePostProcess()
    {
        var scene = SceneManager.GetActiveScene();
        var canvas = Object.FindObjectsByType<Canvas>(FindObjectsInactive.Include, FindObjectsSortMode.None)
                           .Where(c => c.transform.parent == null && c.gameObject.activeInHierarchy)
                           .OrderByDescending(c => c.GetComponentsInChildren<RectTransform>(true).Length)
                           .FirstOrDefault();
        if (!canvas) { EditorUtility.DisplayDialog("Menu 3D", "Pas de Canvas racine actif dans la scène ouverte.", "OK"); return; }

        var cam = Camera.main;
        if (!cam || cam.targetTexture || cam.GetComponent<Menu3DSceneCamera>())
            cam = Object.FindObjectsByType<Camera>(FindObjectsInactive.Exclude, FindObjectsSortMode.None)
                        .FirstOrDefault(c => !c.targetTexture && !c.GetComponent<Menu3DSceneCamera>());
        if (!cam) { EditorUtility.DisplayDialog("Menu 3D", "Pas de caméra principale dans la scène ouverte.", "OK"); return; }

        var shader = Shader.Find(CompositingShaderName);
        if (!shader) { EditorUtility.DisplayDialog("Menu 3D", $"Shader « {CompositingShaderName} » introuvable.", "OK"); return; }
        var rp = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;

        Undo.IncrementCurrentGroup();
        Undo.SetCurrentGroupName("Post-process du menu dans le jeu");

        // --- Feature sur tous les renderers (2D et 3D), calques de couleur conservée
        var keepMask = KeepColorMask();
        if (rp && shader) InstallFeatureOnRenderers(rp, shader, keepMask);

        // --- Profil propre au jeu : pas de tonemapping, rouge/jaune/bleu/vert épargnés partout,
        //     luminosité 0.3, contraste 0, aberration 0.3. Indépendant du profil du menu.
        var gameProfile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(GameProfilePath);
        bool createdProfile = !gameProfile;
        if (createdProfile)
        {
            gameProfile = ScriptableObject.CreateInstance<VolumeProfile>();
            AssetDatabase.CreateAsset(gameProfile, GameProfilePath);
        }
        bool createdComp = !gameProfile.TryGet(out BlenderCompositing gameComp);
        if (createdComp) gameComp = AddOverride<BlenderCompositing>(gameProfile, true);
        gameComp.active = true;
        if (createdComp || EditorUtility.DisplayDialog("Menu 3D",
                "Le profil du jeu existe déjà. Réappliquer ses valeurs de référence (pas de tonemapping, 4 couleurs, " +
                "luminosité 0.3, contraste 0, aberration 0.3) ? Tes retouches seraient écrasées.",
                "Réappliquer", "Garder mes valeurs"))
            ApplyGameCompositingValues(gameComp);
        // Le jeu n'a pas de tonemapping : s'il en reste un (ancienne version du profil), on le coupe.
        if (gameProfile.TryGet(out Tonemapping tone)) { tone.active = false; EditorUtility.SetDirty(tone); }
        EditorUtility.SetDirty(gameComp);
        EditorUtility.SetDirty(gameProfile);
        AssetDatabase.SaveAssets();

        // L'ancien Volume partagé avec le menu (version précédente de cette étape) n'a plus sa place ici.
        var sharedVol = GameObject.Find(VolumeName);
        if (sharedVol) Undo.DestroyObjectImmediate(sharedVol);

        var gameVolGo = GameObject.Find(GameVolumeName);
        if (!gameVolGo) gameVolGo = GameObject.Find("Game Post-Process (surcharge)");
        if (!gameVolGo) { gameVolGo = new GameObject(GameVolumeName); Undo.RegisterCreatedObjectUndo(gameVolGo, "Post-process"); }
        Undo.RecordObject(gameVolGo, "Post-process");
        gameVolGo.name = GameVolumeName;
        gameVolGo.layer = 0;
        var gameVol = GetOrAdd<Volume>(gameVolGo);
        Undo.RecordObject(gameVol, "Post-process");
        gameVol.isGlobal = true;
        gameVol.priority = 0f;
        gameVol.weight = 1f;
        gameVol.sharedProfile = gameProfile;

        // --- Caméra principale → caméra UI avec post-process (elle ne rendait que sa couleur de fond)
        int layerUi = LayerMask.NameToLayer(KeepColorUiLayerName);
        Undo.RecordObject(cam, "Caméra UI");
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;   // garde sa couleur de fond
        cam.cullingMask |= (1 << UiLayer) | (layerUi >= 0 ? 1 << layerUi : 0);
        cam.allowHDR = true;
        var data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.None;
        data.volumeLayerMask = 1 << 0;
        var sync = GetOrAdd<Menu3DUiCamera>(cam.gameObject);
        Undo.RecordObject(sync, "Caméra UI");
        sync.canvas = canvas;
        sync.planeDistance = UiPlaneDistance;

        Undo.RecordObject(canvas, "Canvas");
        canvas.renderMode = RenderMode.ScreenSpaceCamera;
        canvas.worldCamera = cam;
        canvas.planeDistance = UiPlaneDistance;
        canvas.pixelPerfect = false;
        EditorUtility.SetDirty(canvas);
        sync.Sync();

        EnsureKeepColorUi(canvas);

        EditorSceneManager.MarkSceneDirty(scene);
        string msg = $"Post-process du jeu installé dans « {scene.name} » : Volume « {GameVolumeName} » ({Path.GetFileName(GameProfilePath)} — " +
                     $"sans tonemapping, rouge/jaune/bleu/vert épargnés, luminosité 0.3, aberration 0.3), " +
                     $"caméra « {cam.name} » en caméra UI avec post-process, Canvas « {canvas.name} » en Screen Space – Camera.\n" +
                     $"Les éléments 2D à garder en couleur vont sous « {KeepColorUiName} ».";
        Debug.Log("[Menu 3D] " + msg);
        EditorUtility.DisplayDialog("Menu 3D", msg, "OK");
    }

    // ------------------------------------------------------------------ APERÇU HORS PLAY

    const string PreviewMenu = "Tools/Menu 3D/Aperçu du compositing hors Play";

    /// <summary>Coche/décoche l'aperçu du compositing (N&B, trame, aberration) hors Play, Game view et Scene view.</summary>
    [MenuItem(PreviewMenu, priority = 200)]
    public static void ToggleCompositingPreview()
    {
        BlenderCompositingFeature.EditorPreview = !BlenderCompositingFeature.EditorPreview;
        Menu.SetChecked(PreviewMenu, BlenderCompositingFeature.EditorPreview);
        SceneView.RepaintAll();
        UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        Debug.Log($"[Menu 3D] Aperçu du compositing hors Play : {(BlenderCompositingFeature.EditorPreview ? "activé" : "coupé")} " +
                  "(le rendu en Play et en build n'est pas concerné).");
    }

    [MenuItem(PreviewMenu, true)]
    static bool ToggleCompositingPreviewValidate()
    {
        Menu.SetChecked(PreviewMenu, BlenderCompositingFeature.EditorPreview);
        return true;
    }

    [MenuItem("Tools/Menu 3D/Faire de MainMenu3D la scène de démarrage")]
    public static void MakeStartupScene()
    {
        if (!File.Exists(TargetScenePath))
        {
            EditorUtility.DisplayDialog("Menu 3D", "MainMenu3D.unity n'existe pas encore (étape 2).", "OK");
            return;
        }
        var scenes = EditorBuildSettings.scenes.Where(s => s.path != TargetScenePath).ToList();
        scenes.Insert(0, new EditorBuildSettingsScene(TargetScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
        Debug.Log("[Menu 3D] MainMenu3D est maintenant la première scène des Build Settings.");
    }
}
