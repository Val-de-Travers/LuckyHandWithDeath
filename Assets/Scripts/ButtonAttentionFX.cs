using UnityEngine;
using UnityEngine.UI;

// Attire l'œil du joueur sur le bon bouton d'action aux moments clés, et donne du
// répondant au clic.
//
// Règles de mise en avant (réévaluées à chaque frame d'après l'état "interactable" réel
// des boutons, donc sans dépendre des nombreux endroits qui les activent/désactivent) :
//  • ROLL et BANK cliquables en même temps → les deux brillent ; ROLL tremble par
//    à-coups et un reflet balaie BANK.
//  • Un SEUL bouton d'action cliquable (ROLL, BANK ou NEXT) → il brille.
//  • Sinon → aucun effet.
//
// Pression : le bouton s'enfonce tant qu'il est maintenu, puis au clic (souris ou
// raccourci clavier, qui passe aussi par onClick) il s'écrase brièvement et rebondit
// vers sa taille d'origine.
//
// La brillance est un simple contour pulsé (composant UI.Outline ajouté à la demande sur
// l'Image du bouton) : provisoire, il pourra être remplacé par un visuel dédié.
// Tremblement et pression passent par la rotation/échelle locales, que les LayoutGroup
// ne touchent pas ; l'état d'origine est restauré dès qu'aucun effet n'est actif.
[DisallowMultipleComponent]
public class ButtonAttentionFX : MonoBehaviour
{
    public Button rollButton;
    public Button bankButton;
    public Button nextButton;

    [Header("Brillance du contour")]
    public Color glowColor = GameColors.Points; // rouge du jeu (#E34C4C)
    [Tooltip("Épaisseur (px) du contour au creux / au sommet de la pulsation.")]
    public Vector2 glowWidthRange = new Vector2(2f, 6f);
    [Tooltip("Opacité du contour au creux / au sommet de la pulsation.")]
    public Vector2 glowAlphaRange = new Vector2(0.3f, 0.95f);
    [Tooltip("Pulsations par seconde.")]
    public float glowPulseSpeed = 1.2f;
    [Tooltip("Durée (s) du fondu d'apparition / disparition de l'effet.")]
    public float fadeDuration = 0.2f;

    [Header("Tremblement (ROLL quand BANK est aussi possible)")]
    [Tooltip("Intervalle (s) entre deux salves de tremblement.")]
    public float shakeInterval = 1.6f;
    [Tooltip("Durée (s) d'une salve.")]
    public float shakeDuration = 0.45f;
    [Tooltip("Amplitude max de la rotation (degrés).")]
    public float shakeAngle = 5f;
    [Tooltip("Oscillations par seconde pendant la salve.")]
    public float shakeFrequency = 22f;
    [Tooltip("Gonflement d'échelle au début de la salve (0.06 = +6 %).")]
    public float shakeScalePunch = 0.06f;

    [Header("Reflet (BANK quand ROLL est aussi possible)")]
    [Tooltip("Couleur du reflet lumineux qui balaie ROLL.")]
    public Color shineColor = new Color(1f, 0.95f, 0.85f, 0.55f);
    [Tooltip("Intervalle (s) entre deux passages du reflet.")]
    public float shineInterval = 3.6f;
    [Tooltip("Durée (s) d'un passage de gauche à droite.")]
    public float shineDuration = 1.1f;
    [Tooltip("Largeur du reflet, en fraction de la largeur du bouton.")]
    public float shineWidth = 0.3f;
    [Tooltip("Inclinaison du reflet (degrés).")]
    public float shineAngle = 20f;

    [Header("Pression au clic")]
    [Tooltip("Échelle tant que le bouton est maintenu enfoncé.")]
    public float holdScale = 0.93f;
    [Tooltip("Échelle au plus bas de l'écrasement, juste après le clic.")]
    public float pushScale = 0.86f;
    [Tooltip("Durée (s) de l'écrasement.")]
    public float pushInDuration = 0.06f;
    [Tooltip("Durée (s) du retour à la taille d'origine (avec léger rebond).")]
    public float pushOutDuration = 0.22f;

    class State
    {
        public Button button;
        public Graphic graphic;
        public Outline outline;
        public ButtonPressRelay relay;
        public UnityEngine.Events.UnityAction onClick;

        public Vector3 baseScale = Vector3.one;
        public Quaternion baseRotation = Quaternion.identity;
        public bool baseCaptured;
        public bool transformDirty;   // le transform est actuellement modifié par l'effet

        public float intensity;       // 0..1, fondu de la brillance
        public float shakeTimer = -1f; // < 0 : pas en mode tremblement
        public float holdAmount;      // 0..1, enfoncement tant que maintenu
        public float pushTimer = -1f; // < 0 : pas d'animation de clic en cours
        public float pushFrom = 1f;   // échelle de départ de l'écrasement

        public GameObject shineRoot;  // masque à la forme du bouton
        public RectTransform shineBar;
        public Image shineImage;
        public float shineAmount;     // 0..1, fondu du reflet
        public float shineTimer = -1f; // < 0 : pas en mode reflet
    }

    static Sprite _shineSprite;

    State _roll, _bank, _next;

    public void Init(Button roll, Button bank, Button next)
    {
        rollButton = roll; bankButton = bank; nextButton = next;
        Release(ref _roll); Release(ref _bank); Release(ref _next);
    }

    State Get(ref State s, Button b)
    {
        if (s != null && s.button == b) return s;
        Release(ref s);
        if (!b) return null;

        s = new State { button = b, graphic = b.targetGraphic };
        var st = s;
        st.relay = b.GetComponent<ButtonPressRelay>();
        if (!st.relay) st.relay = b.gameObject.AddComponent<ButtonPressRelay>();
        st.onClick = () => StartPush(st);
        b.onClick.AddListener(st.onClick);
        return s;
    }

    static bool Usable(Button b) => b && b.interactable && b.gameObject.activeInHierarchy;

    void LateUpdate()
    {
        var r = Get(ref _roll, rollButton);
        var b = Get(ref _bank, bankButton);
        var n = Get(ref _next, nextButton);

        bool rOn = Usable(rollButton), bOn = Usable(bankButton), nOn = Usable(nextButton);
        int count = (rOn ? 1 : 0) + (bOn ? 1 : 0) + (nOn ? 1 : 0);

        bool rollOrBank = rOn && bOn;
        bool glowRoll = (count == 1 && rOn) || rollOrBank;
        bool glowBank = (count == 1 && bOn) || rollOrBank;
        bool glowNext = count == 1 && nOn;

        float dt = Time.unscaledDeltaTime;
        Tick(r, glowRoll, rollOrBank, false, dt);
        Tick(b, glowBank, false, rollOrBank, dt);
        Tick(n, glowNext, false, false, dt);
    }

    void Tick(State s, bool glow, bool shake, bool shine, float dt)
    {
        if (s == null || !s.button) return;

        float step = fadeDuration > 0f ? dt / fadeDuration : 1f;
        s.intensity = Mathf.MoveTowards(s.intensity, glow ? 1f : 0f, step);
        ApplyGlow(s);

        // --- Reflet balayant ---
        // Le reflet en cours de passage termine sa course pendant son fondu de sortie.
        if (shine || s.shineAmount > 0f) s.shineTimer = s.shineTimer < 0f ? 0f : s.shineTimer + dt;
        s.shineAmount = Mathf.MoveTowards(s.shineAmount, shine ? 1f : 0f, step);
        if (s.shineAmount <= 0f) s.shineTimer = -1f;
        ApplyShine(s);

        // --- Tremblement ---
        if (shake) s.shakeTimer = s.shakeTimer < 0f ? 0f : s.shakeTimer + dt;
        else s.shakeTimer = -1f;

        // --- Maintien enfoncé ---
        bool held = s.relay && s.relay.IsHeld && s.button.interactable;
        s.holdAmount = Mathf.MoveTowards(s.holdAmount, held ? 1f : 0f, dt / 0.05f);

        // --- Composition rotation / échelle ---
        float angle = 0f, scale = 1f;
        bool active = false;

        if (s.shakeTimer >= 0f && ShakeSample(s.shakeTimer, out float a, out float p))
        {
            angle += a; scale *= p; active = true;
        }

        if (s.pushTimer >= 0f)
        {
            s.pushTimer += dt;
            scale *= PushSample(s, out bool done);
            if (done) s.pushTimer = -1f;
            active = true;
        }
        else if (s.holdAmount > 0f)
        {
            scale *= Mathf.Lerp(1f, holdScale, s.holdAmount);
            active = true;
        }

        if (active)
        {
            CaptureBase(s);
            var t = s.button.transform;
            t.localRotation = s.baseRotation * Quaternion.Euler(0f, 0f, angle);
            t.localScale = s.baseScale * scale;
            s.transformDirty = true;
        }
        else if (s.transformDirty)
        {
            RestoreTransform(s);
        }
    }

    void StartPush(State s)
    {
        // On part de l'échelle courante (bouton éventuellement déjà enfoncé par le maintien).
        s.pushFrom = Mathf.Lerp(1f, holdScale, s.holdAmount);
        s.holdAmount = 0f;
        s.pushTimer = 0f;
    }

    float PushSample(State s, out bool done)
    {
        float t = s.pushTimer;
        done = false;
        if (t < pushInDuration)
            return Mathf.Lerp(s.pushFrom, pushScale, EaseOutQuad(t / Mathf.Max(pushInDuration, 0.0001f)));

        float k = (t - pushInDuration) / Mathf.Max(pushOutDuration, 0.0001f);
        if (k >= 1f) { done = true; return 1f; }
        return Mathf.LerpUnclamped(pushScale, 1f, EaseOutBack(k));
    }

    bool ShakeSample(float timer, out float angle, out float punch)
    {
        angle = 0f; punch = 1f;
        // Première salve après un court délai, pour ne pas trembler pile au moment où la situation apparaît.
        const float delay = 0.35f;
        if (timer < delay) return false;
        float interval = Mathf.Max(shakeInterval, shakeDuration + 0.01f);
        float phase = (timer - delay) % interval;
        if (phase > shakeDuration) return false;

        float k = phase / shakeDuration;
        angle = Mathf.Sin(phase * shakeFrequency * Mathf.PI * 2f) * shakeAngle * (1f - k);
        punch = 1f + shakeScalePunch * Mathf.Sin(k * Mathf.PI);
        return true;
    }

    static float EaseOutQuad(float x) => 1f - (1f - x) * (1f - x);

    static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        float m = x - 1f;
        return 1f + c3 * m * m * m + c1 * m * m;
    }

    void ApplyGlow(State s)
    {
        if (!s.graphic) return;

        if (s.intensity <= 0f)
        {
            if (s.outline) s.outline.enabled = false;
            return;
        }

        if (!s.outline)
        {
            // Outline propre à l'effet : on ne réutilise pas un éventuel Outline posé à la main.
            s.outline = s.graphic.gameObject.AddComponent<Outline>();
            s.outline.useGraphicAlpha = false;
            s.outline.hideFlags = HideFlags.DontSave;
        }

        float p = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * glowPulseSpeed * Mathf.PI * 2f);
        float w = Mathf.Lerp(glowWidthRange.x, glowWidthRange.y, p);
        var c = glowColor;
        c.a *= Mathf.Lerp(glowAlphaRange.x, glowAlphaRange.y, p) * s.intensity;

        s.outline.effectColor = c;
        s.outline.effectDistance = new Vector2(w, -w);
        s.outline.enabled = true;
    }

    void ApplyShine(State s)
    {
        if (s.shineAmount <= 0f || s.shineTimer < 0f)
        {
            if (s.shineRoot) s.shineRoot.SetActive(false);
            return;
        }

        // Première passe peu après l'apparition, puis à intervalle régulier.
        const float delay = 0.2f;
        float interval = Mathf.Max(shineInterval, shineDuration + 0.01f);
        float phase = s.shineTimer < delay ? -1f : (s.shineTimer - delay) % interval;
        if (phase < 0f || phase > shineDuration)
        {
            if (s.shineRoot) s.shineRoot.SetActive(false);
            return;
        }

        EnsureShine(s);
        if (!s.shineRoot) return;
        s.shineRoot.SetActive(true);

        var rect = ((RectTransform)s.button.transform).rect;
        float w = rect.width, h = rect.height;
        float barW = Mathf.Max(4f, w * shineWidth);
        float margin = barW + h * Mathf.Abs(Mathf.Tan(shineAngle * Mathf.Deg2Rad));

        float k = phase / shineDuration;
        float x = Mathf.Lerp(-margin, w + margin, k * k * (3f - 2f * k)); // smoothstep

        s.shineBar.sizeDelta = new Vector2(barW, h * 3f);
        s.shineBar.anchoredPosition = new Vector2(x, 0f);
        s.shineBar.localRotation = Quaternion.Euler(0f, 0f, -shineAngle);

        var c = shineColor;
        c.a *= s.shineAmount;
        s.shineImage.color = c;
    }

    void EnsureShine(State s)
    {
        if (s.shineRoot) return;

        // Masque à la forme exacte du bouton (même sprite), invisible lui-même : le reflet
        // ne déborde jamais des coins arrondis. Placé en dernier pour passer aussi sur le texte.
        var root = new GameObject("AttentionShine", typeof(RectTransform), typeof(CanvasRenderer),
                                  typeof(Image), typeof(Mask), typeof(LayoutElement));
        root.hideFlags = HideFlags.DontSave;
        root.layer = s.button.gameObject.layer;
        var rt = (RectTransform)root.transform;
        rt.SetParent(s.button.transform, false);
        rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
        rt.SetAsLastSibling();
        root.GetComponent<LayoutElement>().ignoreLayout = true;

        var maskImg = root.GetComponent<Image>();
        maskImg.raycastTarget = false;
        if (s.graphic is Image src && src.sprite)
        {
            maskImg.sprite = src.sprite;
            maskImg.type = src.type;
            maskImg.pixelsPerUnitMultiplier = src.pixelsPerUnitMultiplier;
        }
        root.GetComponent<Mask>().showMaskGraphic = false;

        var bar = new GameObject("Bar", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        bar.hideFlags = HideFlags.DontSave;
        bar.layer = root.layer;
        var brt = (RectTransform)bar.transform;
        brt.SetParent(rt, false);
        brt.anchorMin = brt.anchorMax = new Vector2(0f, 0.5f);
        brt.pivot = new Vector2(0.5f, 0.5f);

        var img = bar.GetComponent<Image>();
        img.sprite = ShineSprite();
        img.raycastTarget = false;

        s.shineRoot = root;
        s.shineBar = brt;
        s.shineImage = img;
    }

    // Dégradé horizontal doux (transparent → opaque → transparent) pour le reflet.
    static Sprite ShineSprite()
    {
        if (_shineSprite) return _shineSprite;
        const int n = 64;
        var tex = new Texture2D(n, 1, TextureFormat.RGBA32, false)
        {
            wrapMode = TextureWrapMode.Clamp,
            filterMode = FilterMode.Bilinear,
            hideFlags = HideFlags.DontSave
        };
        for (int i = 0; i < n; i++)
        {
            float a = Mathf.Sin(Mathf.PI * (i + 0.5f) / n);
            tex.SetPixel(i, 0, new Color(1f, 1f, 1f, a * a));
        }
        tex.Apply();
        _shineSprite = Sprite.Create(tex, new Rect(0, 0, n, 1), new Vector2(0.5f, 0.5f));
        _shineSprite.hideFlags = HideFlags.DontSave;
        return _shineSprite;
    }

    static void CaptureBase(State s)
    {
        if (s.baseCaptured) return;
        var t = s.button.transform;
        s.baseRotation = t.localRotation;
        s.baseScale = t.localScale;
        s.baseCaptured = true;
    }

    static void RestoreTransform(State s)
    {
        if (s.button && s.baseCaptured)
        {
            s.button.transform.localRotation = s.baseRotation;
            s.button.transform.localScale = s.baseScale;
        }
        s.transformDirty = false;
    }

    static void Release(ref State s)
    {
        if (s == null) return;
        ResetVisual(s);
        if (s.button && s.onClick != null) s.button.onClick.RemoveListener(s.onClick);
        if (s.shineRoot) Destroy(s.shineRoot);
        s = null;
    }

    static void ResetVisual(State s)
    {
        if (s == null) return;
        if (s.transformDirty) RestoreTransform(s);
        if (s.outline) s.outline.enabled = false;
        if (s.shineRoot) s.shineRoot.SetActive(false);
        s.intensity = 0f;
        s.shineAmount = 0f;
        s.shineTimer = -1f;
        s.shakeTimer = -1f;
        s.pushTimer = -1f;
        s.holdAmount = 0f;
    }

    void OnDisable()
    {
        ResetVisual(_roll); ResetVisual(_bank); ResetVisual(_next);
    }

    void OnDestroy()
    {
        Release(ref _roll); Release(ref _bank); Release(ref _next);
    }
}
