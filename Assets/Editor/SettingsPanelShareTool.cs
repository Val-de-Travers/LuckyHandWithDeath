using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

// ===================== PANNEAU OPTIONS PARTAGÉ (menu ↔ jeu) =====================
// Un seul panneau de réglages pour tout le jeu, sans copier-coller :
//   1. Dans MainMenu3D, le SettingsPanel du MenuUI devient le prefab Assets/Prefabs/SettingsPanel
//      (l'objet de la scène y est relié : rien ne change dans le menu).
//   2. Dans SampleScene, une instance du prefab est posée à côté du menu de pause « Esc », avec son
//      propre MenuUI (ajouté sur l'instance) câblé sur les mêmes réglages que celui du menu.
// Modifier le prefab met donc à jour les deux scènes. Relancer l'outil remplace l'instance du jeu
// (utile si de nouveaux réglages ont été ajoutés au MenuUI du menu).
// ================================================================================

public static class SettingsPanelShareTool
{
    const string MenuScenePath = "Assets/Scenes/MainMenu3D.unity";
    const string GameScenePath = "Assets/Scenes/SampleScene.unity";
    const string PrefabPath = "Assets/Prefabs/SettingsPanel.prefab";
    const string InstanceName = "SettingsPanel";

    // Référence d'un champ du MenuUI du menu vers un objet DU PANNEAU, exprimée relativement au panneau.
    struct FieldLink { public string property; public string relPath; public System.Type type; }

    [MenuItem("Tools/Options/Partager le panneau Options avec la scène de jeu")]
    static void Run()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

        // ---------- 1. Menu : prefab + relevé des champs ----------
        var menuScene = EditorSceneManager.OpenScene(MenuScenePath, OpenSceneMode.Single);
        var menuUI = FindInScene<MenuUI>(menuScene);
        if (!menuUI || !menuUI.SettingsPanel)
        {
            EditorUtility.DisplayDialog("Panneau Options", "Aucun MenuUI avec un SettingsPanel dans " + MenuScenePath + ".", "OK");
            return;
        }
        var panelGo = menuUI.SettingsPanel.gameObject;

        GameObject prefab;
        if (PrefabUtility.IsPartOfPrefabInstance(panelGo))
        {
            prefab = PrefabUtility.GetCorrespondingObjectFromSource(panelGo);
        }
        else
        {
            System.IO.Directory.CreateDirectory("Assets/Prefabs");
            prefab = PrefabUtility.SaveAsPrefabAssetAndConnect(panelGo, PrefabPath, InteractionMode.AutomatedAction);
            EditorSceneManager.MarkSceneDirty(menuScene);
            EditorSceneManager.SaveScene(menuScene);
        }
        if (!prefab)
        {
            EditorUtility.DisplayDialog("Panneau Options", "Impossible de créer le prefab " + PrefabPath + ".", "OK");
            return;
        }

        var links = CollectLinks(menuUI, panelGo.transform);

        // ---------- 2. Jeu : instance + MenuUI câblé ----------
        var gameScene = EditorSceneManager.OpenScene(GameScenePath, OpenSceneMode.Single);

        // Relance : on retire l'instance posée précédemment.
        foreach (var root in gameScene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t && t.name == InstanceName && PrefabUtility.GetCorrespondingObjectFromSource(t.gameObject) == prefab)
                    Object.DestroyImmediate(t.gameObject);

        var esc = FindByName(gameScene, "Esc");
        Transform parent = esc ? esc.parent : FindInScene<Canvas>(gameScene)?.transform;
        if (!parent)
        {
            EditorUtility.DisplayDialog("Panneau Options", "Aucun Canvas (ni objet « Esc ») dans " + GameScenePath + ".", "OK");
            return;
        }

        var inst = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
        inst.name = InstanceName;
        inst.transform.SetAsLastSibling();
        // Actif dans la scène : son MenuUI doit recevoir Awake au chargement (il masque lui-même
        // le panneau). Inactif, il ne s'éveillerait qu'à la première ouverture… et se refermerait.
        inst.SetActive(true);

        var ui = inst.GetComponent<MenuUI>();
        if (!ui) ui = Undo.AddComponent<MenuUI>(inst);

        var so = new SerializedObject(ui);
        so.FindProperty("settingsPanel").objectReferenceValue = inst.transform;
        int wired = 0;
        foreach (var l in links)
        {
            var target = string.IsNullOrEmpty(l.relPath) ? inst.transform : inst.transform.Find(l.relPath);
            if (!target) continue;
            Object value = l.type == typeof(GameObject) ? target.gameObject
                         : l.type == typeof(Transform) || l.type == typeof(RectTransform) ? (Object)target
                         : target.GetComponent(l.type);
            var prop = so.FindProperty(l.property);
            if (prop != null && value) { prop.objectReferenceValue = value; wired++; }
        }
        // Le panneau du jeu ne lance ni partie ni tutoriel.
        var scene = so.FindProperty("gameSceneName");
        if (scene != null) scene.stringValue = "";
        so.ApplyModifiedPropertiesWithoutUndo();

        EditorSceneManager.MarkSceneDirty(gameScene);
        EditorSceneManager.SaveScene(gameScene);
        Selection.activeGameObject = inst;

        EditorUtility.DisplayDialog("Panneau Options",
            $"Prefab : {AssetDatabase.GetAssetPath(prefab)}\n" +
            $"Instance posée dans {GameScenePath} (à côté de « {(esc ? esc.name : parent.name)} »), " +
            $"{wired} réglage(s) câblé(s).\n\nLe bouton OptionsButton du menu Échap l'ouvre.", "OK");
    }

    // Champs du MenuUI qui pointent vers un objet situé DANS le panneau (dropdowns, sliders…).
    static List<FieldLink> CollectLinks(MenuUI ui, Transform panel)
    {
        var list = new List<FieldLink>();
        var so = new SerializedObject(ui);
        var it = so.GetIterator();
        bool enter = true;
        while (it.NextVisible(enter))
        {
            enter = false;
            if (it.propertyType != SerializedPropertyType.ObjectReference || it.name == "settingsPanel") continue;
            var obj = it.objectReferenceValue;
            Transform t = obj is Component c ? c.transform : obj is GameObject g ? g.transform : null;
            if (!t || !(t == panel || t.IsChildOf(panel))) continue;
            list.Add(new FieldLink { property = it.propertyPath, relPath = RelativePath(panel, t), type = obj.GetType() });
        }
        return list;
    }

    static string RelativePath(Transform root, Transform t)
    {
        var parts = new List<string>();
        for (var cur = t; cur && cur != root; cur = cur.parent) parts.Insert(0, cur.name);
        return string.Join("/", parts);
    }

    static T FindInScene<T>(Scene scene) where T : Component
    {
        foreach (var root in scene.GetRootGameObjects())
        {
            var c = root.GetComponentInChildren<T>(true);
            if (c) return c;
        }
        return null;
    }

    static Transform FindByName(Scene scene, string name)
    {
        foreach (var root in scene.GetRootGameObjects())
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name && t.GetComponentInParent<Canvas>(true)) return t;
        return null;
    }
}
