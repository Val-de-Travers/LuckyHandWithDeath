using UnityEngine;

// ===================== COMPOSITING ADOUCI SUR LE PANNEAU D'OPTIONS =====================
// Le compositing du menu (pixelisation, trame, aberration chromatique) s'applique à tout le
// Canvas, panneau d'Options compris : ses textes y deviennent difficiles à lire.
// Tant que les Options sont ouvertes, ce composant transmet au compositing le rectangle du
// panneau (et des listes déroulantes ouvertes) : seul ce rectangle reçoit les réglages doux
// ci-dessous, le fond de l'image garde le compositing complet. Le noir et blanc, la couleur
// conservée et le contraste restent ceux du menu partout. Passage en fondu.
// =======================================================================================

public class MenuOptionsCompositingSoftener : MonoBehaviour
{
    [Tooltip("Logique de menu (panneau d'Options). Vide = trouvé dans la scène.")]
    public MenuUI menuUI;

    [Header("Réglages sur le panneau d'Options")]
    [Tooltip("Taille des blocs de pixelisation. 1 = aucune pixelisation.")]
    [Range(1, 16)] public int pixelate = 1;
    [Tooltip("Force de la trame de Bayer.")]
    [Range(0f, 1f)] public float ditherIntensity = 0.15f;
    [Tooltip("Nombre de niveaux par canal : plus il y en a, moins les dégradés et l'anticrénelage " +
             "du texte sont écrasés.")]
    [Range(2, 256)] public int colorAmount = 64;
    [Tooltip("Décalage des canaux R et B, en pixels écran.")]
    [Range(0f, 32f)] public float chromaticOffset = 0.25f;

    [Header("Zone")]
    [Tooltip("Marge (pixels écran) ajoutée autour du panneau.")]
    public float padding = 4f;
    [Tooltip("Inclut les listes déroulantes ouvertes (créées par TMP hors du panneau).")]
    public bool includeDropdownLists = true;
    [Tooltip("Durée (s) du fondu à l'ouverture / la fermeture des Options.")]
    public float fadeDuration = 0.2f;

    float weight;
    Rect lastRect;
    static readonly Vector3[] s_corners = new Vector3[4];

    void Start()
    {
        if (!menuUI) menuUI = FindFirstObjectByType<MenuUI>();
    }

    void LateUpdate()
    {
        var panel = menuUI ? menuUI.SettingsPanel : null;
        bool open = panel && panel.gameObject.activeInHierarchy;

        float step = fadeDuration > 0f ? Time.unscaledDeltaTime / fadeDuration : 1f;
        weight = Mathf.MoveTowards(weight, open ? 1f : 0f, step);

        // Panneau ouvert : le rectangle suit le panneau. En fondu de fermeture, on garde le dernier.
        if (open && TryGetScreenRect(panel, out var r))
        {
            if (includeDropdownLists) AddDropdownLists(panel, ref r);
            lastRect = r;
        }

        float sw = Mathf.Max(1, Screen.width), sh = Mathf.Max(1, Screen.height);
        BlenderCompositingFeature.softZone = new BlenderCompositingFeature.SoftZone
        {
            uvRect = Rect.MinMaxRect((lastRect.xMin - padding) / sw, (lastRect.yMin - padding) / sh,
                                     (lastRect.xMax + padding) / sw, (lastRect.yMax + padding) / sh),
            weight = weight,
            pixelate = pixelate,
            ditherIntensity = ditherIntensity,
            colorAmount = colorAmount,
            chromaticOffset = chromaticOffset,
        };
    }

    // Rectangle écran (pixels, origine en bas à gauche) d'un RectTransform de l'UI.
    static bool TryGetScreenRect(RectTransform rt, out Rect rect)
    {
        rect = default;
        var canvas = rt.GetComponentInParent<Canvas>();
        if (!canvas) return false;
        var root = canvas.rootCanvas;
        var cam = root.renderMode == RenderMode.ScreenSpaceOverlay ? null : root.worldCamera;

        rt.GetWorldCorners(s_corners);
        Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
        for (int i = 0; i < 4; i++)
        {
            Vector2 p = RectTransformUtility.WorldToScreenPoint(cam, s_corners[i]);
            min = Vector2.Min(min, p);
            max = Vector2.Max(max, p);
        }
        rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        return true;
    }

    // TMP_Dropdown ouvre sa liste (« Dropdown List ») à la racine du Canvas, hors du panneau.
    static void AddDropdownLists(RectTransform panel, ref Rect r)
    {
        var canvas = panel.GetComponentInParent<Canvas>();
        if (!canvas) return;
        var root = canvas.rootCanvas.transform;
        for (int i = 0; i < root.childCount; i++)
        {
            var c = root.GetChild(i) as RectTransform;
            if (!c || !c.gameObject.activeInHierarchy || c.name != "Dropdown List") continue;
            if (TryGetScreenRect(c, out var lr))
                r = Rect.MinMaxRect(Mathf.Min(r.xMin, lr.xMin), Mathf.Min(r.yMin, lr.yMin),
                                    Mathf.Max(r.xMax, lr.xMax), Mathf.Max(r.yMax, lr.yMax));
        }
    }

    void OnDisable()
    {
        weight = 0f;
        BlenderCompositingFeature.softZone = default;
    }
}
