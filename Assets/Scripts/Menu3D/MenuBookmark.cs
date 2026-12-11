using UnityEngine;
using UnityEngine.Events;
using TMPro;

// ============================ MARQUE-PAGE CLIQUABLE DU MENU 3D ============================
// Chaque « plane » de la scène Blender qui sert de bouton (Tutoriel, Nouvelle partie, Options,
// Quitter) porte ce composant. Il ne détecte rien lui-même : c'est Menu3DController qui lance
// le rayon depuis la caméra et appelle SetHovered / Activate. Ici on ne s'occupe que :
//   · de savoir QUELLE action ce marque-page déclenche ;
//   · du retour visuel de survol (le marque-page se soulève, grossit un peu, s'éclaircit) ;
//   · d'un petit son optionnel ;
//   · d'un UnityEvent pour brancher plus tard la main squelette (ex. « la main se pose
//     dessus » quand on survole, « la main appuie » quand on clique).
//
// RETOUR VISUEL SANS TOUCHER AU MATÉRIAU
//   L'éclaircissement passe par un MaterialPropertyBlock sur _BaseColor (URP Lit) : aucun
//   matériau n'est instancié ni modifié sur disque, et plusieurs marque-pages peuvent partager
//   le même matériau Blender sans s'influencer.
//
// LIBELLÉ
//   Un TextMeshPro 3D (enfant « Label », posé par Tools/Menu 3D) affiche le texte sur la plane. Il
//   suit le marque-page dans son soulèvement et change de couleur au survol (labelColor →
//   labelHoverColor). Le texte lui-même vient de « Label Text », pour pouvoir le traduire plus tard
//   sans toucher à la scène.
//
// COLLIDER
//   Le rayon a besoin d'un Collider. L'outil Tools/Menu 3D ajoute un BoxCollider calé sur le
//   mesh avec une épaisseur minimale : un MeshCollider sur une plane fine n'est touché que par
//   sa face avant, ce qui rend le bouton muet si la normale Blender tourne le dos à la caméra.
// ==========================================================================================

public enum MenuBookmarkAction { Tutorial, NewGame, Options, Quit }

[DisallowMultipleComponent]
public class MenuBookmark : MonoBehaviour
{
    [Header("Action")]
    public MenuBookmarkAction action = MenuBookmarkAction.NewGame;

    [Header("Survol — déplacement")]
    [Tooltip("De combien le marque-page se soulève au survol, en unités monde. 0 = immobile.")]
    public float hoverLift = 0.03f;
    [Tooltip("Direction du soulèvement, dans l'espace LOCAL de l'objet. Pour une plane Blender " +
             "importée avec conversion d'axes, la normale est +Y (Up).")]
    public Vector3 liftDirection = Vector3.up;
    [Tooltip("Facteur d'échelle au survol. 1 = pas de changement.")]
    [Min(0.1f)] public float hoverScale = 1.04f;

    [Header("Survol — couleur")]
    [Tooltip("Multiplicateur appliqué à la couleur de base du matériau au survol. " +
             "> 1 éclaircit, < 1 assombrit. Blanc = aucun changement.")]
    public Color hoverTint = new Color(1.25f, 1.25f, 1.25f, 1f);

    [Header("Libellé")]
    [Tooltip("TextMeshPro 3D posé sur la plane (créé par l'outil, enfant « Label »).")]
    public TMP_Text label;
    [Tooltip("Texte affiché. Vide = on garde ce qui est écrit dans le composant TextMeshPro.")]
    public string labelText;
    [Tooltip("Couleur du texte au repos.")]
    public Color labelColor = new Color(0.16f, 0.10f, 0.06f);
    [Tooltip("Couleur du texte au survol.")]
    public Color labelHoverColor = new Color(1f, 0.90f, 0.60f);

    [Header("Animation")]
    [Tooltip("Vitesse de transition entre repos et survol (plus grand = plus sec).")]
    [Min(0.1f)] public float hoverSpeed = 12f;

    [Header("Sons (optionnels, joués via AudioManager s'il existe)")]
    public AudioClip hoverSfx;
    public AudioClip clickSfx;

    [Header("Événements")]
    [Tooltip("Déclenché quand le survol commence (true) ou finit (false). " +
             "Pratique pour piloter l'Animator de la main squelette.")]
    public UnityEvent<bool> onHoverChanged;
    [Tooltip("Déclenché au clic, AVANT que l'action (changement de scène, options...) ne parte.")]
    public UnityEvent onActivated;

    public bool IsHovered { get; private set; }

    // Pose de repos, mémorisée au démarrage pour que l'animation soit toujours relative à elle.
    Vector3 restLocalPos;
    Vector3 restLocalScale;
    float hover01;              // 0 = repos, 1 = survolé (interpolé)

    Renderer[] renderers;
    MaterialPropertyBlock mpb;
    Color[] baseColors;         // couleur d'origine de chaque renderer (matériau partagé)
    static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
    static readonly int ColorId = Shader.PropertyToID("_Color");

    void Awake()
    {
        FitCollider(gameObject); // sans collider (ou avec une boîte d'épaisseur nulle), le rayon passe à travers
        restLocalPos = transform.localPosition;
        restLocalScale = transform.localScale;

        ApplyLabel();

        // Les renderers de la plane (pas celui du libellé : il a sa propre couleur de survol).
        renderers = System.Array.FindAll(GetComponentsInChildren<Renderer>(true),
                                         r => !label || !r.transform.IsChildOf(label.transform));
        baseColors = new Color[renderers.Length];
        for (int i = 0; i < renderers.Length; i++)
        {
            var m = renderers[i].sharedMaterial;
            baseColors[i] = Color.white;
            if (!m) continue;
            if (m.HasProperty(BaseColorId)) baseColors[i] = m.GetColor(BaseColorId);
            else if (m.HasProperty(ColorId)) baseColors[i] = m.GetColor(ColorId);
        }
        mpb = new MaterialPropertyBlock();
    }

    void OnValidate()
    {
        ApplyLabel();
        if (label) label.color = labelColor;
    }

    /// <summary>Pousse « Label Text » dans le TextMeshPro (si renseigné).</summary>
    public void ApplyLabel()
    {
        if (label && !string.IsNullOrEmpty(labelText) && label.text != labelText) label.text = labelText;
    }

    void OnDisable()
    {
        // Retour propre au repos si l'objet est désactivé en plein survol.
        IsHovered = false;
        hover01 = 0f;
        ApplyPose();
    }

    void Update()
    {
        float target = IsHovered ? 1f : 0f;
        if (Mathf.Approximately(hover01, target)) return;
        hover01 = Mathf.MoveTowards(hover01, target, hoverSpeed * Time.unscaledDeltaTime);
        ApplyPose();
    }

    void ApplyPose()
    {
        float k = Mathf.SmoothStep(0f, 1f, hover01);
        transform.localPosition = restLocalPos + liftDirection.normalized * (hoverLift * k);
        transform.localScale = restLocalScale * Mathf.Lerp(1f, hoverScale, k);
        if (label) label.color = Color.Lerp(labelColor, labelHoverColor, k);

        if (renderers == null) return;
        for (int i = 0; i < renderers.Length; i++)
        {
            var r = renderers[i];
            if (!r) continue;
            var m = r.sharedMaterial;
            if (!m) continue;
            var tinted = Color.Lerp(baseColors[i], baseColors[i] * hoverTint, k);
            tinted.a = baseColors[i].a;
            r.GetPropertyBlock(mpb);
            if (m.HasProperty(BaseColorId)) mpb.SetColor(BaseColorId, tinted);
            else if (m.HasProperty(ColorId)) mpb.SetColor(ColorId, tinted);
            r.SetPropertyBlock(mpb);
        }
    }

    /// <summary>
    /// Garantit un BoxCollider calé sur le mesh, avec une épaisseur minimale : une boîte plate
    /// (épaisseur 0, ce que donne « Add Component » sur une plane) n'est pas touchée de façon fiable
    /// par Physics.Raycast. Utilisé à l'exécution et par l'outil Tools/Menu 3D.
    /// </summary>
    public static BoxCollider FitCollider(GameObject go, float minThicknessWorld = 0.02f)
    {
        var box = go.GetComponent<BoxCollider>();
        if (!box)
        {
            var other = go.GetComponent<Collider>();
            if (other) return null; // l'auteur a mis un autre type de collider : on respecte
            box = go.AddComponent<BoxCollider>();
        }

        var mf = go.GetComponent<MeshFilter>();
        var b = mf && mf.sharedMesh ? mf.sharedMesh.bounds : new Bounds(box.center, box.size);
        var ls = go.transform.lossyScale;
        var size = b.size;
        size.x = Mathf.Max(size.x, minThicknessWorld / Mathf.Max(Mathf.Abs(ls.x), 1e-4f));
        size.y = Mathf.Max(size.y, minThicknessWorld / Mathf.Max(Mathf.Abs(ls.y), 1e-4f));
        size.z = Mathf.Max(size.z, minThicknessWorld / Mathf.Max(Mathf.Abs(ls.z), 1e-4f));
        if (box.center != b.center || box.size != size)
        {
            box.center = b.center;
            box.size = size;
        }
        return box;
    }

    /// <summary>Appelé par Menu3DController quand le curseur entre ou sort du marque-page.</summary>
    public void SetHovered(bool hovered)
    {
        if (IsHovered == hovered) return;
        IsHovered = hovered;
        if (hovered && hoverSfx && AudioManager.Instance) AudioManager.Instance.PlaySfx(hoverSfx);
        onHoverChanged?.Invoke(hovered);
    }

    /// <summary>Appelé par Menu3DController au clic. Le contrôleur exécute ensuite l'action.</summary>
    public void Activate()
    {
        if (clickSfx && AudioManager.Instance) AudioManager.Instance.PlaySfx(clickSfx);
        onActivated?.Invoke();
    }
}
