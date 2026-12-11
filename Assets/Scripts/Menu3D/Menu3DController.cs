using UnityEngine;
using UnityEngine.EventSystems;

#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

// ============================ CONTRÔLEUR DU MENU 3D ============================
// Fait le lien entre la scène Blender importée et la logique de menu existante (MenuUI).
//
// PRINCIPE
//   · Chaque frame, un rayon part de la caméra vers le curseur et cherche un MenuBookmark.
//   · Le marque-page touché passe en survol ; un clic gauche l'active et déclenche l'action
//     correspondante sur MenuUI (les mêmes méthodes que les Buttons du Canvas 2D).
//   · Tant que le panneau Options est ouvert (ou que le curseur est sur un élément d'UI),
//     le décor 3D ne réagit pas : l'UI garde la priorité.
//
// PARALLAXE
//   La caméra vient de Blender, son cadrage est celui que tu as composé. Le parallaxe
//   n'ajoute qu'une rotation de quelques dixièmes de degré suivant la souris, autour de
//   cette pose de référence ; mets « Parallax Degrees » à 0 pour un cadrage strictement fixe.
//
// INSTALLATION
//   Tout est fait par Tools/Menu 3D/Installer le décor dans la scène ouverte. À la main :
//   un GameObject vide + ce composant, la caméra en « Camera » (sinon Camera.main), MenuUI
//   trouvé automatiquement, et les MenuBookmark posés sur les planes avec un Collider.
// ================================================================================

public class Menu3DController : MonoBehaviour
{
    [Header("Références")]
    [Tooltip("Caméra qui filme le menu. Vide = Camera.main.")]
    public Camera menuCamera;
    [Tooltip("Logique de menu existante (scènes, options, quitter). Vide = trouvé dans la scène.")]
    public MenuUI menuUI;

    [Header("Détection")]
    [Tooltip("Calques sur lesquels le rayon cherche les marque-pages.")]
    public LayerMask raycastMask = ~0;
    [Min(1f)] public float maxDistance = 1000f;
    [Tooltip("Écrit dans la console ce que le rayon touche (survols, clics, obstacles). À couper une fois le menu réglé.")]
    public bool debugLog = false;

    [Header("Parallaxe caméra")]
    [Tooltip("Amplitude de rotation de la caméra suivant la souris, en degrés. 0 = désactivé.")]
    [Range(0f, 5f)] public float parallaxDegrees = 0.8f;
    [Tooltip("Lissage du mouvement (plus grand = plus réactif).")]
    [Min(0.1f)] public float parallaxSmoothing = 4f;

    MenuBookmark hovered;
    Quaternion cameraRestRotation;
    Vector2 parallaxCurrent;    // en [-1, 1]², lissé

    void Start()
    {
        // La caméra qui filme le décor (celle de la RenderTexture) ; Camera.main est la caméra UI.
        if (!menuCamera) menuCamera = Menu3DSceneCamera.Current ? Menu3DSceneCamera.Current.Camera : Camera.main;
        if (!menuUI) menuUI = FindFirstObjectByType<MenuUI>();

        // Compositing adouci pendant les Options (lisibilité) : posé à la main ou ajouté ici.
        if (menuUI && !FindFirstObjectByType<MenuOptionsCompositingSoftener>())
            gameObject.AddComponent<MenuOptionsCompositingSoftener>().menuUI = menuUI;

        if (menuCamera) cameraRestRotation = menuCamera.transform.localRotation;

        if (!menuCamera) Debug.LogWarning("[Menu3D] Aucune caméra : le menu 3D ne peut pas détecter les clics.", this);
        if (!menuUI) Debug.LogWarning("[Menu3D] Aucun MenuUI dans la scène : les clics ne feront rien.", this);

        var bookmarks = FindObjectsByType<MenuBookmark>(FindObjectsSortMode.None);
#if UNITY_WEBGL && !UNITY_EDITOR
        // Navigateur : « Quitter » n'a pas de sens, on retire le marque-page.
        foreach (var b in bookmarks)
            if (b.action == MenuBookmarkAction.Quit) b.gameObject.SetActive(false);
#endif
        if (bookmarks.Length == 0)
            Debug.LogWarning("[Menu3D] Aucun MenuBookmark dans la scène : lance Tools/Menu 3D/4. Vérifier et réparer.", this);
        foreach (var b in bookmarks)
            if (!b.GetComponentInChildren<Renderer>())
                Debug.LogWarning($"[Menu3D] « {b.name} » porte un MenuBookmark mais aucun mesh : il ne peut être ni vu ni cliqué.", b);
        if (debugLog)
            Debug.Log($"[Menu3D] Prêt : caméra {(menuCamera ? menuCamera.name : "aucune")}, {bookmarks.Length} marque-page(s).", this);
    }

    void Update()
    {
        if (!menuCamera) return;

        bool uiBlocks = (menuUI && menuUI.IsSettingsOpen)
                        || (EventSystem.current && EventSystem.current.IsPointerOverGameObject());

        Vector2 mousePos;
        bool clicked;
        if (!ReadMouse(out mousePos, out clicked)) { SetHovered(null); return; }

        UpdateParallax(mousePos, uiBlocks);

        if (uiBlocks) { SetHovered(null); return; }

        MenuBookmark hit = null;
        var ray = menuCamera.ScreenPointToRay(mousePos);
        bool touched = Physics.Raycast(ray, out var info, maxDistance, raycastMask, QueryTriggerInteraction.Collide);
        if (touched) hit = info.collider.GetComponentInParent<MenuBookmark>();

        if (debugLog && clicked)
            Debug.Log(touched
                ? $"[Menu3D] Clic : rayon sur « {info.collider.name} »{(hit ? $" → marque-page {hit.action}" : " (pas un marque-page)")}"
                : "[Menu3D] Clic : le rayon ne touche aucun collider.", this);

        SetHovered(hit);

        if (clicked && hovered) Trigger(hovered);
    }

    void SetHovered(MenuBookmark b)
    {
        if (hovered == b) return;
        if (hovered) hovered.SetHovered(false);
        hovered = b;
        if (hovered) hovered.SetHovered(true);
        if (debugLog && hovered) Debug.Log($"[Menu3D] Survol : {hovered.name} ({hovered.action})", hovered);
    }

    void Trigger(MenuBookmark b)
    {
        b.Activate();
        if (!menuUI) return;
        switch (b.action)
        {
            case MenuBookmarkAction.Tutorial: menuUI.StartTutorial(); break;
            case MenuBookmarkAction.NewGame:  menuUI.StartGame();     break;
            case MenuBookmarkAction.Options:  menuUI.OpenSettings();  break;
            case MenuBookmarkAction.Quit:     menuUI.QuitGame();      break;
        }
    }

    void UpdateParallax(Vector2 mousePos, bool frozen)
    {
        if (parallaxDegrees <= 0f) return;
        // Souris ramenée en [-1, 1] sur chaque axe ; figée au centre quand l'UI est ouverte.
        Vector2 target = frozen ? Vector2.zero
            : new Vector2(mousePos.x / Screen.width * 2f - 1f, mousePos.y / Screen.height * 2f - 1f);
        target.x = Mathf.Clamp(target.x, -1f, 1f);
        target.y = Mathf.Clamp(target.y, -1f, 1f);
        parallaxCurrent = Vector2.Lerp(parallaxCurrent, target, 1f - Mathf.Exp(-parallaxSmoothing * Time.unscaledDeltaTime));

        // Yaw suit X, pitch suit Y (inversé : souris en haut = caméra regarde un peu plus haut).
        var offset = Quaternion.Euler(-parallaxCurrent.y * parallaxDegrees, parallaxCurrent.x * parallaxDegrees, 0f);
        menuCamera.transform.localRotation = cameraRestRotation * offset;
    }

    static bool ReadMouse(out Vector2 pos, out bool clicked)
    {
#if ENABLE_INPUT_SYSTEM
        var m = Mouse.current;
        if (m == null) { pos = default; clicked = false; return false; }
        pos = m.position.ReadValue();
        clicked = m.leftButton.wasPressedThisFrame;
        return true;
#else
        pos = Input.mousePosition;
        clicked = Input.GetMouseButtonDown(0);
        return true;
#endif
    }
}
