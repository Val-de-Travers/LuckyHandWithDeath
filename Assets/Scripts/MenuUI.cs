using System.Linq;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;

#if TMP_PRESENT || TEXTMESHPRO_PRESENT
using TMPro;
#endif

#if UNITY_EDITOR
using UnityEditor;
#endif

// NEW INPUT SYSTEM
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;   // Keyboard.current, Gamepad.current, etc.
#endif

public class MenuUI : MonoBehaviour
{
    [Header("Refs")]
    [SerializeField] private Button startTutorial;
    [SerializeField] private Button startButton;
    [SerializeField] private Button settingsButton;
    [SerializeField] private RectTransform settingsPanel;
    [SerializeField] private Button closeSettingsButton;
    [SerializeField] private Button quitButton;

    [Header("Options — Résolution")]
    [Tooltip("Liste déroulante des résolutions supportées par l'écran (remplie en code).")]
    [SerializeField] private TMPro.TMP_Dropdown resolutionDropdown;

    [Header("Options — Audio")]
    [SerializeField] private Slider musicVolumeSlider;
    [SerializeField] private Slider sfxVolumeSlider;

    [Header("Options — Affichage")]
    [Tooltip("Mode d'affichage : Plein écran, Plein écran fenêtré, Fenêtré (options remplies en code).")]
    [SerializeField] private TMPro.TMP_Dropdown displayModeDropdown;

    [Header("Options — Graphismes")]
    [Tooltip("Niveau de détail graphique (Bas / Moyen / Élevé). Laisser vide : la liste est créée " +
             "en code dans la section « Écran », par copie d'une liste existante.")]
    [SerializeField] private TMPro.TMP_Dropdown graphicsDropdown;

    [Header("Options — Raccourcis")]
    [Tooltip("Bouton cliquable qui affiche/reconfigure la touche du bouton d'action 'Relancer'.")]
    [SerializeField] private Button rollKeyButton;
    [SerializeField] private Button bankKeyButton;
    [Tooltip("Bouton du raccourci 'Next' (= Terminer le tour).")]
    [SerializeField] private Button nextKeyButton;
    [Tooltip("Libellés affichant la lettre de la touche (enfants des boutons ci-dessus).")]
    [SerializeField] private TMPro.TMP_Text rollKeyLabel;
    [SerializeField] private TMPro.TMP_Text bankKeyLabel;
    [SerializeField] private TMPro.TMP_Text nextKeyLabel;

    [Header("Options — Langue")]
    [Tooltip("Liste des langues. Pour l'instant purement indicatif (la bascule viendra plus tard).")]
    [SerializeField] private TMPro.TMP_Dropdown languageDropdown;

    [Header("Version")]
    [Tooltip("Libellé affichant la version du jeu (Player Settings > Version). Si vide, cherche l'objet 'TextVersion'.")]
    [SerializeField] private TMPro.TMP_Text versionLabel;

    [Header("Scene")]
    [Tooltip("Scène de jeu. Le tutoriel se joue dans CETTE scène (son TutorialManager s'active " +
             "quand le bouton Tutorial est utilisé).")]
    [SerializeField] private string gameSceneName = "GameScene";

    const string PREF_FULLSCREEN = "pref_fullscreen";     // ancien réglage (migration)
    const string PREF_DISPLAY_MODE = "pref_display_mode"; // 0 plein écran, 1 plein écran fenêtré, 2 fenêtré
    const string PREF_RESOLUTION = "pref_resolution";     // "largeurxhauteur"
    const string PREF_LANGUAGE = "pref_language";         // 0 Français, 1 English

    // Reconfiguration d'un raccourci en cours (null = aucune écoute).
    GameAction? listeningAction = null;

    // Ordre des entrées du dropdown de mode d'affichage
    static readonly FullScreenMode[] DisplayModes =
    {
        FullScreenMode.ExclusiveFullScreen, // Plein écran
        FullScreenMode.FullScreenWindow,    // Plein écran fenêtré (borderless)
        FullScreenMode.Windowed,            // Fenêtré
    };
    static readonly string[] DisplayModeLabels = { "Plein écran", "Plein écran fenêtré", "Fenêtré" };
    int displayModeIndex = 1;

    // Résolutions proposées (dédoublonnées par largeur×hauteur)
    readonly System.Collections.Generic.List<Vector2Int> resolutionChoices = new();

    void Awake()
    {
        if (startButton) startButton.onClick.AddListener(StartGame);
        if (startTutorial) startTutorial.onClick.AddListener(StartTutorial);
        if (settingsButton) settingsButton.onClick.AddListener(() => ToggleSettings(true));
        if (closeSettingsButton) closeSettingsButton.onClick.AddListener(() => ToggleSettings(false));
        if (quitButton) quitButton.onClick.AddListener(QuitGame);
        if (settingsPanel) settingsPanel.gameObject.SetActive(false);

        // Le dropdown du mode d'affichage n'est pas assigné dans les scènes : on le retrouve par son nom.
        if (!displayModeDropdown && settingsPanel)
            displayModeDropdown = settingsPanel.GetComponentsInChildren<TMPro.TMP_Dropdown>(true)
                .FirstOrDefault(d => d.name == "ScreensDropdown");

#if UNITY_WEBGL && !UNITY_EDITOR
        // Navigateur : pas de fenêtre à fermer ni à redimensionner (la page itch.io s'en charge).
        if (quitButton) quitButton.gameObject.SetActive(false);
        if (resolutionDropdown) resolutionDropdown.gameObject.SetActive(false);
        if (displayModeDropdown) displayModeDropdown.gameObject.SetActive(false);
#else
        // Mode d'affichage sauvegardé (migration depuis l'ancien réglage plein écran on/off)
        int defaultMode = PlayerPrefs.GetInt(PREF_FULLSCREEN, 1) == 1 ? 1 : 2;
        displayModeIndex = Mathf.Clamp(PlayerPrefs.GetInt(PREF_DISPLAY_MODE, defaultMode), 0, DisplayModes.Length - 1);
        ApplyDisplayMode(displayModeIndex);

        SetupDisplayModeDropdown();
        SetupResolutionDropdown();
#endif
        SetupGraphicsDropdown();
        SetupVolumeSliders();
        SetupShortcuts();
        SetupLanguageDropdown();
        SetupVersionLabel();
    }

    // ----- Version du jeu (bas gauche du menu)
    void SetupVersionLabel()
    {
        if (!versionLabel)
        {
            var go = GameObject.Find("TextVersion");
            if (go) versionLabel = go.GetComponent<TMPro.TMP_Text>();
        }
        if (versionLabel) versionLabel.text = $"Version : {Application.version}";
    }

    void Update()
    {
        // ----- Reconfiguration d'un raccourci : on capture la prochaine touche.
        if (listeningAction.HasValue)
        {
#if ENABLE_INPUT_SYSTEM
            var lkb = Keyboard.current;
            if (lkb != null && lkb.escapeKey.wasPressedThisFrame) { LastEscapeFrame = Time.frameCount; CancelRebind(); return; }
#else
            if (Input.GetKeyDown(KeyCode.Escape)) { LastEscapeFrame = Time.frameCount; CancelRebind(); return; }
#endif
            if (KeyBindings.TryCapture(out KeyCode captured))
                CompleteRebind(captured);
            return; // pendant l'écoute, on ignore les autres raccourcis
        }

        // ----- Clavier (Escape pour fermer, F11 pour basculer plein écran)
#if ENABLE_INPUT_SYSTEM
        var kb = Keyboard.current;
        if (kb != null)
        {
            if (settingsPanel && settingsPanel.gameObject.activeSelf && kb.escapeKey.wasPressedThisFrame)
            { LastEscapeFrame = Time.frameCount; ToggleSettings(false); }

            // F11 : bascule Fenêtré ↔ Plein écran fenêtré
            if (kb.f11Key.wasPressedThisFrame)
                ToggleWindowedShortcut();
        }

        // Optionnel : Gamepad (Start/Options pour ouvrir/fermer les réglages)
        var pad = Gamepad.current;
        if (pad != null && pad.startButton.wasPressedThisFrame)
        {
            bool show = !(settingsPanel && settingsPanel.gameObject.activeSelf);
            ToggleSettings(show);
        }
#else
        // Legacy Input Manager
        if (settingsPanel && settingsPanel.gameObject.activeSelf && Input.GetKeyDown(KeyCode.Escape))
        { LastEscapeFrame = Time.frameCount; ToggleSettings(false); }
        if (Input.GetKeyDown(KeyCode.F11))
            ToggleWindowedShortcut();
#endif
    }

    // ===================== ACTIONS DU MENU =====================
    // Publiques : elles sont aussi déclenchées par les marque-pages 3D (Menu3DController),
    // pas seulement par les Buttons du Canvas — qui peuvent d'ailleurs être absents.

    /// <summary>Vrai tant que le panneau Options est affiché (le menu 3D ignore alors les clics).</summary>
    public bool IsSettingsOpen => settingsPanel && settingsPanel.gameObject.activeSelf;

    /// <summary>Panneau Options (lu par le compositing du menu pour l'adoucir à cet endroit).</summary>
    public RectTransform SettingsPanel => settingsPanel;

    /// <summary>
    /// Image (Time.frameCount) où ce panneau a consommé la touche Échap (fermeture, annulation d'un
    /// raccourci). Le menu de pause du jeu s'en sert pour ne pas réagir à la même pression.
    /// </summary>
    public int LastEscapeFrame { get; private set; } = -1;

    public void StartGame()
    {
        TutorialScene.Requested = false; // partie normale : le TutorialManager s'effacera
        if (!string.IsNullOrEmpty(gameSceneName))
            SceneManager.LoadScene(gameSceneName, LoadSceneMode.Single);
    }

    // Le tutoriel se joue dans la scène de jeu : on charge la même scène en demandant le tuto.
    public void StartTutorial()
    {
        TutorialScene.Requested = true;
        if (!string.IsNullOrEmpty(gameSceneName))
            SceneManager.LoadScene(gameSceneName, LoadSceneMode.Single);
    }

    public void OpenSettings() => ToggleSettings(true);
    public void CloseSettings() => ToggleSettings(false);

    public void QuitGame()
    {
#if UNITY_EDITOR
        EditorApplication.isPlaying = false; // en éditeur : sortir du mode Play
#else
        Application.Quit();
#endif
    }

    // ===================== OPTIONS : RÉSOLUTION =====================

    void SetupResolutionDropdown()
    {
        if (!resolutionDropdown) return;

        // Résolutions supportées, dédoublonnées par largeur×hauteur
        // (les variantes de fréquence d'affichage sont ignorées).
        resolutionChoices.Clear();
        foreach (var r in Screen.resolutions)
        {
            var size = new Vector2Int(r.width, r.height);
            if (!resolutionChoices.Contains(size)) resolutionChoices.Add(size);
        }
        // Secours (éditeur / liste vide) : au moins la résolution actuelle
        var current = new Vector2Int(Screen.width, Screen.height);
        if (resolutionChoices.Count == 0) resolutionChoices.Add(current);

        resolutionDropdown.ClearOptions();
        var labels = new System.Collections.Generic.List<string>();
        foreach (var s in resolutionChoices) labels.Add($"{s.x} × {s.y}");
        resolutionDropdown.AddOptions(labels);

        // Sélection initiale : préférence sauvegardée, sinon la résolution actuelle
        var wanted = current;
        var saved = PlayerPrefs.GetString(PREF_RESOLUTION, "");
        var parts = saved.Split('x');
        if (parts.Length == 2 && int.TryParse(parts[0], out int sw) && int.TryParse(parts[1], out int sh))
            wanted = new Vector2Int(sw, sh);

        int index = resolutionChoices.IndexOf(wanted);
        if (index < 0) index = resolutionChoices.IndexOf(current);
        if (index < 0) index = resolutionChoices.Count - 1;

        resolutionDropdown.SetValueWithoutNotify(index);
        resolutionDropdown.RefreshShownValue();
        resolutionDropdown.onValueChanged.AddListener(OnResolutionChanged);

        // Applique la préférence sauvegardée au lancement (no-op dans l'éditeur)
        if (saved != "" && wanted != current && resolutionChoices.Contains(wanted))
            Screen.SetResolution(wanted.x, wanted.y, Screen.fullScreenMode);
    }

    void OnResolutionChanged(int index)
    {
        if (index < 0 || index >= resolutionChoices.Count) return;
        var s = resolutionChoices[index];
        Screen.SetResolution(s.x, s.y, Screen.fullScreenMode);
        PlayerPrefs.SetString(PREF_RESOLUTION, $"{s.x}x{s.y}");
        PlayerPrefs.Save();
    }

    // ===================== OPTIONS : AUDIO =====================

    void SetupVolumeSliders()
    {
        if (musicVolumeSlider)
        {
            musicVolumeSlider.minValue = 0f;
            musicVolumeSlider.maxValue = 1f;
            musicVolumeSlider.SetValueWithoutNotify(AudioManager.SavedMusicVolume);
            musicVolumeSlider.onValueChanged.AddListener(OnMusicVolumeChanged);
        }
        if (sfxVolumeSlider)
        {
            sfxVolumeSlider.minValue = 0f;
            sfxVolumeSlider.maxValue = 1f;
            sfxVolumeSlider.SetValueWithoutNotify(AudioManager.SavedSfxVolume);
            sfxVolumeSlider.onValueChanged.AddListener(OnSfxVolumeChanged);
        }
    }

    void OnMusicVolumeChanged(float v)
    {
        if (AudioManager.Instance) AudioManager.Instance.SetMusicVolume(v);
        else // pas d'AudioManager dans la scène : on persiste quand même le réglage
        {
            PlayerPrefs.SetFloat(AudioManager.PREF_MUSIC_VOLUME, Mathf.Clamp01(v));
            PlayerPrefs.Save();
        }
    }

    void OnSfxVolumeChanged(float v)
    {
        if (AudioManager.Instance) AudioManager.Instance.SetSfxVolume(v);
        else
        {
            PlayerPrefs.SetFloat(AudioManager.PREF_SFX_VOLUME, Mathf.Clamp01(v));
            PlayerPrefs.Save();
        }
    }

    void ToggleSettings(bool show)
    {
        if (settingsPanel) settingsPanel.gameObject.SetActive(show);
        if (!show && listeningAction.HasValue) CancelRebind(); // fermeture pendant une écoute
    }

    // ===================== OPTIONS : RACCOURCIS =====================

    void SetupShortcuts()
    {
        if (rollKeyButton) rollKeyButton.onClick.AddListener(() => BeginRebind(GameAction.Roll));
        if (bankKeyButton) bankKeyButton.onClick.AddListener(() => BeginRebind(GameAction.Bank));
        if (nextKeyButton) nextKeyButton.onClick.AddListener(() => BeginRebind(GameAction.EndRound));
        RefreshShortcutLabels();
    }

    void RefreshShortcutLabels()
    {
        // On ne réécrit pas le libellé en cours d'écoute (il doit rester vide).
        if (rollKeyLabel && !(listeningAction == GameAction.Roll))
            rollKeyLabel.text = KeyBindings.Label(KeyBindings.Get(GameAction.Roll));
        if (bankKeyLabel && !(listeningAction == GameAction.Bank))
            bankKeyLabel.text = KeyBindings.Label(KeyBindings.Get(GameAction.Bank));
        if (nextKeyLabel && !(listeningAction == GameAction.EndRound))
            nextKeyLabel.text = KeyBindings.Label(KeyBindings.Get(GameAction.EndRound));
    }

    Button ButtonFor(GameAction a) =>
        a == GameAction.Roll ? rollKeyButton :
        a == GameAction.Bank ? bankKeyButton : nextKeyButton;

    TMPro.TMP_Text LabelFor(GameAction a) =>
        a == GameAction.Roll ? rollKeyLabel :
        a == GameAction.Bank ? bankKeyLabel : nextKeyLabel;

    void BeginRebind(GameAction a)
    {
        if (listeningAction.HasValue) CancelRebind(); // on relâche une écoute précédente

        listeningAction = a;

        var lbl = LabelFor(a);
        if (lbl) lbl.text = "";                 // la lettre disparaît
        var btn = ButtonFor(a);
        if (btn) btn.interactable = false;      // le bouton devient grisé

        // Évite que la touche pressée ne « valide » le bouton encore sélectionné.
        if (EventSystem.current) EventSystem.current.SetSelectedGameObject(null);
    }

    void CancelRebind()
    {
        if (!listeningAction.HasValue) return;
        var btn = ButtonFor(listeningAction.Value);
        if (btn) btn.interactable = true;
        listeningAction = null;
        RefreshShortcutLabels();
    }

    void CompleteRebind(KeyCode key)
    {
        if (!listeningAction.HasValue) return;
        var a = listeningAction.Value;
        var btn = ButtonFor(a);
        if (btn) btn.interactable = true;
        listeningAction = null;

        KeyBindings.Set(a, key);        // peut échanger avec une autre action en cas de conflit
        RefreshShortcutLabels();        // met à jour les trois libellés
    }

    // ===================== OPTIONS : LANGUE =====================

    void SetupLanguageDropdown()
    {
        if (!languageDropdown) return;

        languageDropdown.ClearOptions();
        languageDropdown.AddOptions(new System.Collections.Generic.List<string> { "Français", "English" });

        int saved = Mathf.Clamp(PlayerPrefs.GetInt(PREF_LANGUAGE, 0), 0, 1);
        languageDropdown.SetValueWithoutNotify(saved);
        languageDropdown.RefreshShownValue();
        languageDropdown.onValueChanged.AddListener(OnLanguageChanged);
    }

    void OnLanguageChanged(int index)
    {
        // Pour l'instant on mémorise seulement le choix ; la bascule de langue
        // effective sera implémentée plus tard.
        PlayerPrefs.SetInt(PREF_LANGUAGE, index);
        PlayerPrefs.Save();
    }

    // ===================== OPTIONS : GRAPHISMES =====================
    // Un seul réglage pour tout ce qui coûte cher à l'image (échelle de rendu, compositing,
    // résolution des dés et du portrait, ombres) : voir GraphicsQuality.
    // La liste n'existe dans aucune scène : plutôt que de demander un câblage dans l'Inspector
    // pour MainMenu ET MainMenu3D, on la fabrique par copie d'une liste déroulante déjà en place,
    // qui porte déjà la bonne police, les bonnes couleurs et le bon gabarit d'options.

    const string GraphicsDropdownName = "GraphicsDropdown";

    void SetupGraphicsDropdown()
    {
        if (!graphicsDropdown && settingsPanel)
            graphicsDropdown = settingsPanel.GetComponentsInChildren<TMPro.TMP_Dropdown>(true)
                .FirstOrDefault(d => d.name == GraphicsDropdownName);

        if (!graphicsDropdown)
        {
            // Modèle à copier, par ordre de préférence : les listes de la section « Écran »
            // d'abord, pour que la copie tombe dans la bonne section.
            var model = displayModeDropdown ? displayModeDropdown
                      : resolutionDropdown ? resolutionDropdown
                      : languageDropdown;
            if (!model) return;   // panneau d'options sans aucune liste : rien à copier
            graphicsDropdown = BuildGraphicsDropdown(model);
        }

        graphicsDropdown.ClearOptions();
        graphicsDropdown.AddOptions(new System.Collections.Generic.List<string>
        {
            "Graphismes : Bas", "Graphismes : Moyen", "Graphismes : Élevé"
        });
        graphicsDropdown.SetValueWithoutNotify(GraphicsQuality.Level);
        graphicsDropdown.RefreshShownValue();
        graphicsDropdown.onValueChanged.AddListener(OnGraphicsChanged);
    }

    void OnGraphicsChanged(int index)
    {
        // GraphicsQuality enregistre le choix et l'applique au pipeline comme aux composants
        // de la scène ouverte : rien d'autre à faire ici.
        GraphicsQuality.Level = index;
    }

    TMPro.TMP_Dropdown BuildGraphicsDropdown(TMPro.TMP_Dropdown model)
    {
        var clone = Instantiate(model, model.transform.parent);
        clone.name = GraphicsDropdownName;
        clone.gameObject.SetActive(true);            // dans le navigateur, le modèle est masqué
        clone.onValueChanged.RemoveAllListeners();   // par précaution : le clone part sans abonné
        clone.interactable = true;

        // Pas de libellé séparé : aucune des listes de cette section n'en a, et les intitulés
        // portent eux-mêmes le nom du réglage.
        var rect = (RectTransform)clone.transform;
        rect.anchoredPosition = RowBelowVisibleSiblings(rect, (RectTransform)model.transform);
        return clone;
    }

    // Place une ligne sous la dernière ligne VISIBLE de sa section. Dans le navigateur, « Écran »
    // et « Résolution » sont masquées : la liste des graphismes y prend naturellement leur place
    // au lieu de laisser un trou. Les lignes de ce panneau sont posées à la main, sans Layout
    // Group, et toutes avec un pivot centré — d'où le calcul direct des bords.
    static Vector2 RowBelowVisibleSiblings(RectTransform self, RectTransform fallback, float gap = 14f)
    {
        var parent = self.parent as RectTransform;
        if (!parent) return fallback.anchoredPosition;

        float lowest = float.MaxValue;
        for (int i = 0; i < parent.childCount; i++)
        {
            var child = parent.GetChild(i) as RectTransform;
            if (!child || child == self || !child.gameObject.activeSelf) continue;
            lowest = Mathf.Min(lowest, child.anchoredPosition.y - child.rect.height * 0.5f);
        }
        if (lowest == float.MaxValue) return fallback.anchoredPosition;   // section entièrement masquée

        return new Vector2(fallback.anchoredPosition.x, lowest - gap - self.rect.height * 0.5f);
    }

    // ===================== OPTIONS : MODE D'AFFICHAGE =====================

    void SetupDisplayModeDropdown()
    {
        if (!displayModeDropdown) return;

        displayModeDropdown.ClearOptions();
        displayModeDropdown.AddOptions(new System.Collections.Generic.List<string>(DisplayModeLabels));
        displayModeDropdown.SetValueWithoutNotify(displayModeIndex);
        displayModeDropdown.RefreshShownValue();
        displayModeDropdown.onValueChanged.AddListener(OnDisplayModeChanged);
    }

    void OnDisplayModeChanged(int index)
    {
        if (index < 0 || index >= DisplayModes.Length) return;
        displayModeIndex = index;
        ApplyDisplayMode(index);
        PlayerPrefs.SetInt(PREF_DISPLAY_MODE, index);
        PlayerPrefs.Save();
    }

    // F11 : bascule rapide Fenêtré ↔ Plein écran fenêtré (synchronise le dropdown)
    void ToggleWindowedShortcut()
    {
        int target = (displayModeIndex == 2) ? 1 : 2;
        if (displayModeDropdown) displayModeDropdown.value = target; // déclenche OnDisplayModeChanged
        else OnDisplayModeChanged(target);
    }

    void ApplyDisplayMode(int index)
    {
        var mode = DisplayModes[Mathf.Clamp(index, 0, DisplayModes.Length - 1)];
#if UNITY_EDITOR
        // En Play dans l'éditeur : pas de vrai changement de mode possible — on maximise
        // la Game View pour les deux modes plein écran (simulateur), via reflection
        // pour ne pas référencer UnityEditor dans un build.
        bool maximize = mode != FullScreenMode.Windowed;
        var editorAsm = System.AppDomain.CurrentDomain.GetAssemblies();
        foreach (var asm in editorAsm)
        {
            if (asm.GetName().Name == "UnityEditor")
            {
                var gameViewType = asm.GetType("UnityEditor.GameView");
                if (gameViewType != null)
                {
                    var getWindow = gameViewType.GetMethod("GetWindow", new System.Type[] { });
                    var gv = getWindow?.Invoke(null, null) as UnityEngine.ScriptableObject;
                    if (gv != null)
                    {
                        var prop = gameViewType.GetProperty("maximized");
                        prop?.SetValue(gv, maximize, null);
                        var focus = gameViewType.GetMethod("Focus");
                        focus?.Invoke(gv, null);
                    }
                }
                break;
            }
        }
#else
        // En build : application directe du mode choisi.
        Screen.fullScreenMode = mode;
#endif
    }
}
