using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The start screen: "What are you making?"
///
/// Two screens over the scene. The first asks the goal, in a typed line or
/// with a chip: a space to fit out (a bedroom, an office, a retail wall) or
/// a product to design (shelving, a desk, a bed frame). The second asks the
/// size — the room's, or the most room the product may take — prefilled from
/// the goal's preset and anything the line said. Continue then sets the
/// space outline, picks the workspace and the profile, and opens the tab the
/// person needs next, with one status line saying what to do.
///
/// How much control a person gets is NOT asked. It follows from the goal
/// (fitting out a space places designs; a product starts with quick tools)
/// and can be changed any time in View › Controls. The only choice shown is
/// "from a design or from scratch", because that changes which tab opens.
///
/// Shown once on a device, then reachable from the project menu as Start
/// again. Never shown in batch mode: the regressions replay startup hooks and
/// must not find the scene under a modal. Built at runtime like the size
/// dialog, so it needs no scene rebuild to change.
/// </summary>
public class StartScreenUI : MonoBehaviour
{
    const string SeenKey = "neospace.start.v1.seen";
    const string LastGoalKey = "neospace.start.v1.goal";
    const float CardWidth = 760f;
    const float Inset = 28f;
    const float Inner = CardWidth - 2f * Inset;   // 704

    static StartScreenUI _instance;

    Canvas _canvas;
    RectTransform _panel;
    GameObject _backdrop;
    RectTransform _content;
    TMP_FontAsset _font, _bodyFont, _fieldFont;
    Sprite _cardSprite;
    float _cardPpu = 1f;
    readonly List<Behaviour> _suppressed = new List<Behaviour>();

    // The answer so far.
    StartGoal _goal;
    SpacePlanningTarget _size;
    bool _fromDesign;
    TMP_InputField _intent, _width, _depth, _height;
    TextMeshProUGUI _feedback;

    static Color Ink => UIThemeController.InkColor;
    static Color Muted => UIThemeController.MutedColor;
    static Color Accent => UIThemeController.AccentColor;
    static Color Card => UIThemeController.CardColor;
    static Color Surface => UIThemeController.SurfaceColor;
    static Color Danger => UIThemeController.DangerColor;

    public static bool IsOpen => _instance != null && _instance._panel != null && _instance._panel.gameObject.activeSelf;

    /// <summary>Whether this device has been through the start screen once.</summary>
    public static bool Seen => PlayerPrefs.HasKey(SeenKey);

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (Application.isBatchMode || Seen)
            return;
        if (Object.FindFirstObjectByType<Canvas>() == null)
            return;
        Show();
    }

    public static void Show()
    {
        if (_instance == null)
        {
            Canvas canvas = Object.FindFirstObjectByType<Canvas>();
            if (canvas == null)
                return;
            var host = new GameObject("StartScreen", typeof(RectTransform));
            host.transform.SetParent(canvas.transform, false);
            Stretch((RectTransform)host.transform);
            _instance = host.AddComponent<StartScreenUI>();
            _instance.Build(canvas);
        }
        _instance.Open();
    }

    /// <summary>
    /// Start again, from the project menu. Guarded like New project: work
    /// on screen that is not saved asks first, an empty scene asks nothing.
    /// </summary>
    public static void ShowAgain()
    {
        var build = Object.FindFirstObjectByType<BuildController>();
        CurrentProject.GuardThen(build, "Start again?",
            "Starting again clears the scene and cannot be undone.",
            "Discard and start", () =>
            {
                // Release tool-owned and typing-owned pauses before the
                // welcome screen captures the controls it will restore.
                ActiveInteraction.Exit();
                Object.FindFirstObjectByType<ProjectPanelUI>(FindObjectsInactive.Include)?.ClosePanel();
                ClearScene();
                Show();
            });
    }

    public static void Hide()
    {
        if (_instance != null)
            _instance.Close();
    }

    static void ClearScene()
    {
        if (SpaceModeController.Active)
            Object.FindFirstObjectByType<SpaceModeController>()?.SpaceClear();
        else
            Object.FindFirstObjectByType<BuildHistory>()?.ClearAll();
        CurrentProject.Forget();
    }

    void OnEnable() => UIThemeController.ThemeChanged += Restyle;
    void OnDisable()
    {
        UIThemeController.ThemeChanged -= Restyle;
        SuppressControls(false);
    }
    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void Update()
    {
        if (!IsOpen)
            return;
        // Fully qualified: this class has an Input(...) widget helper.
        if (UnityEngine.Input.GetKeyDown(KeyCode.Escape))
            Skip();
        PositionResponsive();
    }

    // ------------------------------------------------------------------
    // Build
    // ------------------------------------------------------------------

    void Build(Canvas canvas)
    {
        _canvas = canvas;
        Transform parts = UIChrome.FindPanel(canvas.transform, "PartsPanel");
        if (parts != null)
        {
            var image = parts.GetComponent<Image>();
            if (image != null) { _cardSprite = image.sprite; _cardPpu = image.pixelsPerUnitMultiplier; }
            _font = parts.GetComponentInChildren<TMP_Text>(true)?.font;
        }
        // The borrowed font is the SemiBold of a card title. Titles, section
        // captions and buttons keep it; sentences and typed values are set a
        // weight or two lighter, as the baked panels set theirs.
        _bodyFont = UIType.Regular(canvas, _font);
        _fieldFont = UIType.Medium(canvas, _font);

        _backdrop = new GameObject("Backdrop", typeof(RectTransform), typeof(Image));
        _backdrop.transform.SetParent(transform, false);
        Stretch((RectTransform)_backdrop.transform);
        _backdrop.GetComponent<Image>().color = new Color(0f, 0f, 0f, 0.45f);

        _panel = CardRect("StartCard", transform, 1.2f);
        _panel.anchorMin = _panel.anchorMax = new Vector2(0.5f, 0.5f);
        _panel.pivot = new Vector2(0.5f, 0.5f);
        _panel.sizeDelta = new Vector2(CardWidth, 460f);
        UiPolish.SoftShadow(_panel);

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(_panel, false);
        _content = (RectTransform)contentGo.transform;
        Stretch(_content);

        _panel.gameObject.SetActive(false);
        _backdrop.SetActive(false);
    }

    void Open()
    {
        transform.SetAsLastSibling();
        _backdrop.SetActive(true);
        _panel.gameObject.SetActive(true);
        _goal = null;
        _fromDesign = false;
        ShowAsk();
        SuppressControls(true);
        PositionResponsive();
    }

    void Close()
    {
        if (_panel != null) _panel.gameObject.SetActive(false);
        if (_backdrop != null) _backdrop.SetActive(false);
        SuppressControls(false);
    }

    // ------------------------------------------------------------------
    // Screen one: what are you making?
    // ------------------------------------------------------------------

    void ShowAsk()
    {
        Clear();
        float y = -Inset;
        Text(_content, "Title", "What are you making?", 26f, Inset, y, Inner, 36f, Ink, true);
        y -= 44f;
        var intro = Text(_content, "Intro",
            "Tell us in a line, or pick below. NEOSPACE turns it into a space to fill or a design to build, with the parts, the price and the fit worked out as you go.",
            13f, Inset, y, Inner, 40f, Muted, false);
        intro.textWrappingMode = TextWrappingModes.Normal;
        y -= 50f;

        _intent = Input("Intent", Inset, y, Inner - 84f, 48f,
            "A 3.6 m wall in my bedroom with a wardrobe and shelves", 15f);
        _intent.onSubmit.AddListener(_ => ReadIntent());
        Button("Go", "Go", Inset + Inner - 76f, y, 76f, 48f, Accent, Color.white, ReadIntent);
        y -= 56f;
        _feedback = Text(_content, "Feedback", "Press Go, or pick a room or a product.", 12f, Inset, y, Inner, 18f, Muted, false);
        y -= 30f;

        Section("SPACES", y);
        y -= 20f;
        ChipRow(StartPresets.Of(StartGoalKind.Space), y, 108f);
        y -= 46f;
        Section("PRODUCTS", y);
        y -= 20f;
        ChipRow(StartPresets.Of(StartGoalKind.Product), y, 92f);
        y -= 46f;
        Section("OR", y);
        y -= 20f;
        Button("OpenProject", "Open a project", Inset, y, 150f, 34f, Surface, Ink, OpenProject);
        Button("PasteCode", "Paste a code", Inset + 158f, y, 150f, 34f, Surface, Ink, PasteCode);
        Button("BrowseDesigns", "Browse designs", Inset + 316f, y, 150f, 34f, Surface, Ink, BrowseDesigns);
        y -= 54f;

        Button("Skip", "Skip for now", Inset, y, 130f, 32f, Card, Muted, Skip);
        var note = Text(_content, "Note", "You can start again any time from the project name, top left.",
            11f, Inset + 142f, y - 6f, Inner - 142f, 20f, Muted, false);
        note.alignment = TextAlignmentOptions.MidlineLeft;
        y -= 44f;

        _panel.sizeDelta = new Vector2(CardWidth, -y);
        _intent.ActivateInputField();
    }

    /// <summary>
    /// A row of goal chips, each as wide as its own label plus a shared
    /// padding, so the row runs edge to edge and every label has the same
    /// room. They were all one fixed width: "Display fixture" and "Other
    /// product" reached both edges of a chip that "Seating" rattled about
    /// in. <paramref name="width"/> is the size before measuring.
    /// </summary>
    void ChipRow(IEnumerable<StartGoal> goals, float y, float width)
    {
        const float gap = 8f;
        var chips = new List<RectTransform>();
        var labels = new List<float>();
        float text = 0f;

        foreach (StartGoal goal in goals)
        {
            StartGoal captured = goal;
            bool remembered = PlayerPrefs.GetString(LastGoalKey, string.Empty) == goal.Id;
            RectTransform chip = Button("Goal_" + goal.Id, goal.Label, Inset, y, width, 34f,
                remembered ? Accent : Surface, remembered ? Color.white : Ink,
                () => Choose(captured, captured.Size), 11.5f);
            var label = chip.GetComponentInChildren<TextMeshProUGUI>();
            float wanted = label != null ? Mathf.Ceil(label.preferredWidth) : width - 20f;
            chips.Add(chip);
            labels.Add(wanted);
            text += wanted;
        }

        if (chips.Count == 0)
            return;

        // Share what is left of the row as padding; cap it so a short row
        // does not stretch into a few very wide chips.
        float padding = (Inner - gap * (chips.Count - 1) - text) / (2f * chips.Count);
        padding = Mathf.Clamp(padding, 8f, 22f);

        float x = Inset;
        for (int i = 0; i < chips.Count; i++)
        {
            float chipWidth = labels[i] + 2f * padding;
            Place(chips[i], x, y, chipWidth, 34f);
            x += chipWidth + gap;
        }
    }

    bool _askingDesigner;

    /// <summary>A typed line goes to the AI designer when its service is
    /// reachable, so the sentence becomes furniture. Without the service the
    /// keyword reader below still turns the line into a goal and a size.</summary>
    void ReadIntent()
    {
        if (_askingDesigner) return;
        string line = _intent != null ? _intent.text.Trim() : string.Empty;
        if (line.Length >= 3 && AIDesignChatUI.CanAcceptPrompt)
        {
            StartCoroutine(AskDesigner(line));
            return;
        }
        ReadIntentLocally();
    }

    IEnumerator AskDesigner(string line)
    {
        _askingDesigner = true;
        if (_feedback != null)
        {
            _feedback.text = "Checking the designer…";
            _feedback.color = Muted;
        }
        bool ready = false;
        yield return AIDemoService.Request<AIDemoService.Health>("/health", null,
            (health, error) => ready = error == null && health != null && health.aiConfigured, 3);
        _askingDesigner = false;

        // The card may have been closed or changed while the check ran.
        if (_panel == null || !_panel.gameObject.activeSelf) yield break;
        if (!ready)
        {
            ReadIntentLocally();
            yield break;
        }

        MarkSeen();
        Close();
        var mode = Object.FindFirstObjectByType<SpaceModeController>();
        if (mode != null && SpaceModeController.Active)
            mode.ExitSpaceMode();
        if (!AIDesignChatUI.SubmitPrompt(line))
            SelectionStatus.Set("The designer is busy. Open AI design, top left, and send your line again.", 10f);
    }

    void ReadIntentLocally()
    {
        StartIntent.Reading reading = StartIntent.Read(_intent != null ? _intent.text : string.Empty);
        if (!reading.HasGoal)
        {
            if (_feedback != null)
            {
                _feedback.text = reading.SizeCount > 0
                    ? "Got the size · now pick what it is for, below."
                    : "Not sure what that is yet · pick a room or a product below.";
                _feedback.color = Danger;
            }
            return;
        }
        Choose(reading.Goal, StartIntent.SizeFor(reading, reading.Goal));
    }

    void Choose(StartGoal goal, SpacePlanningTarget size)
    {
        _goal = goal;
        _size = size.IsValid ? size : goal.Size;
        ShowSize();
    }

    // ------------------------------------------------------------------
    // Screen two: the size, and for a product, where it starts from
    // ------------------------------------------------------------------

    void ShowSize()
    {
        Clear();
        float y = -Inset;
        Text(_content, "Title", _goal.SizeQuestion, 26f, Inset, y, Inner, 36f, Ink, true);
        y -= 44f;
        var intro = Text(_content, "Intro", _goal.SizeIntro, 13f, Inset, y, Inner, 40f, Muted, false);
        intro.textWrappingMode = TextWrappingModes.Normal;
        y -= 52f;

        _width = SizeInput("Width", Inset, y, _size.WidthMm);
        _depth = SizeInput("Depth", Inset + 236f, y, _size.DepthMm);
        _height = SizeInput("Height", Inset + 472f, y, _size.HeightMm);
        y -= 82f;

        if (_goal.Kind == StartGoalKind.Product)
        {
            Section("START FROM", y);
            y -= 20f;
            bool anyDesigns = PieceLibrary.LoadAll().Count > 0;
            Button("FromScratch", "Design from scratch", Inset, y, 200f, 36f,
                _fromDesign ? Surface : Accent, _fromDesign ? Ink : Color.white, () => { _fromDesign = false; ShowSize(); });
            Button("FromDesign", anyDesigns ? "One of my designs" : "One of my designs · none saved yet",
                Inset + 208f, y, anyDesigns ? 200f : 280f, 36f,
                _fromDesign ? Accent : Surface, _fromDesign ? Color.white : (anyDesigns ? Ink : Muted),
                () => { if (anyDesigns) { _fromDesign = true; ShowSize(); } });
            y -= 48f;
        }

        _feedback = Text(_content, "Feedback", "Whole millimetres. Allow clearance for installation.", 12f, Inset, y, Inner, 18f, Muted, false);
        y -= 34f;

        Button("Back", "Back", Inset, y, 110f, 38f, Surface, Ink, ShowAsk);
        Button("Continue", "Continue", Inset + Inner - 170f, y, 170f, 38f, Accent, Color.white, Apply);
        y -= 54f;

        var note = Text(_content, "Note",
            _goal.Kind == StartGoalKind.Space
                ? "The room is drawn on the floor. Pick designs below to fill it; change the size later from the Build Kit."
                : "The outline is drawn on the floor and the fit is checked as you build. Change the size later from the Build Kit.",
            11f, Inset, y, Inner, 30f, Muted, false);
        note.textWrappingMode = TextWrappingModes.Normal;
        y -= 40f;

        _panel.sizeDelta = new Vector2(CardWidth, -y);
        _width.ActivateInputField();
    }

    TMP_InputField SizeInput(string label, float x, float y, int valueMm)
    {
        Text(_content, label + "Label", label + " (mm)", 12f, x, y, 200f, 18f, Muted, false);
        TMP_InputField input = Input(label + "Input", x, y - 22f, 200f, 48f, null, 18f);
        input.contentType = TMP_InputField.ContentType.IntegerNumber;
        input.characterLimit = 5;
        input.text = valueMm.ToString(CultureInfo.InvariantCulture);
        // Enter in a size field is Continue; Tab moves between the three.
        input.onSubmit.AddListener(_ => { if (!input.wasCanceled) Apply(); });
        return input;
    }

    // ------------------------------------------------------------------
    // Landing: the answer becomes a workspace
    // ------------------------------------------------------------------

    void Apply()
    {
        if (!SpacePlanningTarget.TryParse(_width.text, _depth.text, _height.text, out SpacePlanningTarget target, out string error))
        {
            _feedback.text = error;
            _feedback.color = Danger;
            return;
        }

        // Restore the previous workspace before the new one changes which
        // controls are enabled. A modal snapshot must not override that choice.
        Close();
        SpacePlanningUI.ApplyTarget(target);

        var mode = Object.FindFirstObjectByType<SpaceModeController>();
        var tabs = Object.FindFirstObjectByType<DockTabs>();

        if (_goal.Kind == StartGoalKind.Space)
        {
            // Fitting out a space: place designs. The Space workspace lands
            // on its Designs tab by itself, and its own idle line says what
            // to do next.
            WorkspaceProfile.Set(WorkspaceProfileKind.Furnish);
            if (mode != null && !SpaceModeController.Active)
                mode.EnterSpaceMode();
        }
        else
        {
            // Making a product: build it. Simple controls unless this device
            // already chose Full or Engineering — a returning designer keeps
            // their parts palette.
            if (!WorkspaceProfile.StartsOnParts)
                WorkspaceProfile.Set(WorkspaceProfileKind.Customise);
            if (mode != null && SpaceModeController.Active)
                mode.ExitSpaceMode();
            UIInteractionState.CurrentExperience = WorkspaceProfile.StartsOnParts
                ? UIInteractionState.Experience.Expert
                : UIInteractionState.Experience.Guided;
            if (tabs != null)
                tabs.Show(_fromDesign ? DockTabs.Page.Designs : DockTabs.Page.Add);
            SelectionStatus.Set(_fromDesign
                ? "Pick one of your designs to place it, then Customise it to make it yours."
                : WorkspaceProfile.StartsOnParts
                    ? "Pick a part below to begin. The outline is your available space."
                    : "Quick tools: Frames stands frames in four clicks, Panels fills a bay. The outline is your space.", 10f);
        }

        PlayerPrefs.SetString(LastGoalKey, _goal.Id);
        MarkSeen();
        FrameScene();
    }

    void Skip()
    {
        MarkSeen();
        Close();
    }

    void OpenProject()
    {
        MarkSeen();
        Close();
        Object.FindFirstObjectByType<ProjectPanelUI>(FindObjectsInactive.Include)?.TogglePanel();
    }

    void PasteCode()
    {
        MarkSeen();
        Close();
        Object.FindFirstObjectByType<ConfigurationCodeUI>()?.ShowLoadDialog();
    }

    void BrowseDesigns()
    {
        MarkSeen();
        Close();
        WorkspaceProfile.Set(WorkspaceProfileKind.Furnish);
        var mode = Object.FindFirstObjectByType<SpaceModeController>();
        if (mode != null && !SpaceModeController.Active)
            mode.EnterSpaceMode();
    }

    static void MarkSeen()
    {
        PlayerPrefs.SetString(SeenKey, System.DateTime.UtcNow.ToString("o"));
        PlayerPrefs.Save();
    }

    static void FrameScene()
    {
        var cad = Object.FindFirstObjectByType<CadCameraController>();
        if (cad != null && cad.isActiveAndEnabled)
            cad.FramePlanningTarget();
    }

    // ------------------------------------------------------------------
    // Widgets, in the house style (same construction as the size dialog)
    // ------------------------------------------------------------------

    void Clear()
    {
        for (int i = _content.childCount - 1; i >= 0; i--)
        {
            GameObject old = _content.GetChild(i).gameObject;
            old.SetActive(false);
            Destroy(old);
        }
        _intent = null;
        _width = _depth = _height = null;
        _feedback = null;
    }

    void Section(string caption, float y)
    {
        var label = Text(_content, "Section_" + caption, caption, 10.5f, Inset, y, Inner, 14f, Muted, true);
        label.characterSpacing = 6f;
    }

    /// <summary>
    /// A rounded card. <paramref name="ppu"/> multiplies the sprite's pixels
    /// per unit like the colour popover does: 1.2 for a panel, 1.6 for a
    /// field, 1.8 for a button — larger means a tighter corner.
    /// </summary>
    RectTransform CardRect(string name, Transform parent, float ppu)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image));
        go.transform.SetParent(parent, false);
        var image = go.GetComponent<Image>();
        image.color = Card;
        StyleCard(image, ppu);
        return (RectTransform)go.transform;
    }

    void StyleCard(Image image, float ppu)
    {
        if (_cardSprite == null)
            return;
        image.sprite = _cardSprite;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = _cardPpu * ppu;
    }

    TextMeshProUGUI Text(RectTransform parent, string name, string value, float size,
        float x, float y, float width, float height, Color color, bool bold)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<TextMeshProUGUI>();
        TMP_FontAsset font = bold || _bodyFont == null ? _font : _bodyFont;
        if (font != null) text.font = font;
        text.fontSize = size;
        text.color = color;
        text.text = value;
        text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.alignment = TextAlignmentOptions.TopLeft;
        if (bold) text.fontStyle = FontStyles.Bold;
        Place(text.rectTransform, x, y, width, height);
        return text;
    }

    TMP_InputField Input(string name, float x, float y, float width, float height, string placeholder, float fontSize)
    {
        RectTransform rt = CardRect(name, _content, 1.6f);
        rt.GetComponent<Image>().color = Surface;
        Place(rt, x, y, width, height);
        var input = rt.gameObject.AddComponent<TMP_InputField>();
        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(rt, false);
        var area = (RectTransform)viewportGo.transform;
        Stretch(area);
        area.offsetMin = new Vector2(14f, 4f);
        area.offsetMax = new Vector2(-14f, -4f);
        var value = Text(area, "Value", string.Empty, fontSize, 0f, 0f, 0f, 0f, Ink, false);
        Stretch(value.rectTransform);
        value.alignment = TextAlignmentOptions.MidlineLeft;
        value.overflowMode = TextOverflowModes.Overflow;
        input.textComponent = value;
        input.textViewport = area;
        input.targetGraphic = rt.GetComponent<Image>();
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.customCaretColor = true;
        input.caretColor = Ink;
        input.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.35f);
        TMP_FontAsset typed = _fieldFont != null ? _fieldFont : _font;
        if (typed != null) input.fontAsset = typed;
        if (!string.IsNullOrEmpty(placeholder))
        {
            var ghost = Text(area, "Placeholder", placeholder, fontSize, 0f, 0f, 0f, 0f, Muted, false);
            Stretch(ghost.rectTransform);
            ghost.alignment = TextAlignmentOptions.MidlineLeft;
            ghost.fontStyle = FontStyles.Italic;
            input.placeholder = ghost;
        }
        return input;
    }

    RectTransform Button(string name, string label, float x, float y, float width, float height,
        Color bg, Color fg, UnityEngine.Events.UnityAction action, float fontSize = 12.5f)
    {
        RectTransform rt = CardRect("Btn_" + name, _content, 1.8f);
        rt.GetComponent<Image>().color = bg;
        Place(rt, x, y, width, height);
        var button = rt.gameObject.AddComponent<Button>();
        button.onClick.AddListener(action);
        var text = Text(rt, "Label", label, fontSize, 0f, 0f, 0f, 0f, fg, true);
        Stretch(text.rectTransform);
        text.alignment = TextAlignmentOptions.Center;
        UiPolish.HoverTint(button);
        return rt;
    }

    void SuppressControls(bool suppress)
    {
        if (suppress)
        {
            if (_suppressed.Count > 0) return;
            foreach (Behaviour controller in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
            {
                if (controller == null || !controller.enabled) continue;
                // Its first Start must wait too, or it enables CAD while Fly is
                // cached here and closing the welcome screen restores both.
                bool workspaceInput = controller is CameraControlManager ||
                    controller is FlyCameraController || controller is CadCameraController ||
                    controller is OrbitCamera || controller is ConfiguratorCameraController ||
                    controller is BuildController || controller is GhostController || controller is FreePartSession ||
                    controller is TemplateSession || controller is SelectionManager || controller is MarqueeSelectionController ||
                    controller is StructureClipboard || controller is BeamResizeSession || controller is PanelLayerMover ||
                    controller is BuildHistory || controller is SpaceModeController || controller is SpaceInteractionController;
                if (!workspaceInput) continue;
                _suppressed.Add(controller);
                controller.enabled = false;
            }
        }
        else
        {
            foreach (Behaviour controller in _suppressed) if (controller != null) controller.enabled = true;
            // Start may not have run on the first visit. Select the saved
            // scheme now, before framing or another dialog pauses the camera.
            foreach (Behaviour controller in _suppressed)
                if (controller != null && controller is CameraControlManager manager && manager.isActiveAndEnabled)
                    manager.EnsureInitialized();
            _suppressed.Clear();
        }
    }

    void PositionResponsive()
    {
        if (_canvas == null || _panel == null) return;
        Rect rect = ((RectTransform)_canvas.transform).rect;
        float scale = Mathf.Min(1f, (rect.width - 24f) / CardWidth, (rect.height - 24f) / Mathf.Max(1f, _panel.sizeDelta.y));
        _panel.localScale = Vector3.one * Mathf.Max(0.2f, scale);
    }

    void Restyle()
    {
        if (_panel == null) return;
        _panel.GetComponent<Image>().color = Card;
        if (IsOpen)
        {
            // Colours are read from the theme as the widgets are built.
            if (_goal == null) ShowAsk(); else ShowSize();
        }
    }

    static void Place(RectTransform rt, float x, float y, float width, float height)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(width, height);
    }

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
