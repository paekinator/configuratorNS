using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// A runtime feature of the shipped player, using bounded design data from the application service.
///
/// THE PANEL IS A CONVERSATION. Each turn is its own bubble — yours on the
/// right, the designer's on the left, the app's own notes outlined — and the
/// composer at the bottom works the way a message box does everywhere else:
/// it has the keyboard as soon as the panel opens, Enter sends, Shift+Enter
/// starts a new line, and it keeps the keyboard after sending so the next
/// refinement can be typed straight away. While a design is being prepared
/// three dots move in the conversation, so a long request never looks like a
/// frozen app.
///
/// The service calls, the generator hand-off and what is saved between
/// launches are unchanged; only how a turn is shown and typed is.
/// </summary>
public sealed class AIDesignChatUI : MonoBehaviour
{
    static AIDesignChatUI _instance;
    public static bool IsOpen => _instance != null && _instance._panel != null && _instance._panel.gameObject.activeSelf;
    public static DesignSpec CurrentDesign => _instance != null && _instance._lastCode != null &&
        _instance.CaptureCode() == _instance._lastCode ? _instance._design : null;
    public static DesignSpec CurrentDesignForCode(string code) => _instance != null &&
        !string.IsNullOrEmpty(code) && code == _instance._lastCode ? _instance._design : null;

    // Geometry, in canvas units. The panel keeps the footprint it has always
    // had: CadCameraController frames the build beside it by its rectangle.
    const float PanelWidth = 430f;
    const float Margin = 20f;
    const float Inner = PanelWidth - 2f * Margin;        // 390
    const float HeaderHeight = 78f;
    const float ComposerBottom = 70f;                    // above the hint line and the action row
    const float ComposerBar = 46f;                       // the composer's own button row
    const float ComposerMinText = 44f;                   // two lines
    const float ComposerMaxText = 132f;                  // six, then it scrolls
    const float ReferenceRow = 60f;
    const float BubbleMaxText = 292f;
    const int MaxBubbles = 60;

    Canvas _canvas;
    TMP_FontAsset _font, _bodyFont, _turnFont;
    Sprite _cardSprite;
    float _cardPpu = 1f;
    RectTransform _panel, _content, _composer, _welcome, _working;
    TextMeshProUGUI _status, _imageCaption, _hint, _title;
    TMP_InputField _prompt;
    ScrollRect _scroll;
    RawImage _image;
    GameObject _imageRow;
    Image _divider;
    UIShape _statusDot;
    UIWorkingDots _dots;
    Button _send, _attach, _share, _reference, _launcher;
    Texture2D _preview;
    string _imageBase64, _conversation, _transcriptText = "", _lastCode;
    DesignSpec _design;
    BuildController _build;
    AIDesignGenerator _generator;
    Coroutine _scrolling;
    bool _busy, _clearImage, _hasReference;
    readonly List<Bubble> _bubbles = new List<Bubble>();
    [Serializable] sealed class SavedChat { public string conversation, transcript, lastCode; public DesignSpec design; public bool hasReference, clearImage; }
    sealed class Bubble { public string who; public RectTransform row; public Image fill; public UIShape outline; public TextMeshProUGUI text; }
    Color Ink => UIThemeController.InkColor;
    Color Muted => UIThemeController.MutedColor;
    Color Card => UIThemeController.CardColor;
    Color Surface => UIThemeController.SurfaceColor;
    Color Accent => UIThemeController.AccentColor;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        _instance = null;
        if (FindFirstObjectByType<BuildController>() == null) return;
        var go = new GameObject("AIDesignChat");
        _instance = go.AddComponent<AIDesignChatUI>();
    }
    IEnumerator Start()
    {
        yield return null;
        _build = FindFirstObjectByType<BuildController>();
        _canvas = FindFirstObjectByType<Canvas>();
        if (_canvas == null || _build == null) yield break;
        var sampleText = _canvas.GetComponentInChildren<TextMeshProUGUI>(true);
        _font = sampleText != null ? sampleText.font : TMP_Settings.defaultFontAsset;
        _bodyFont = UIType.Regular(_canvas, _font);
        _turnFont = UIType.Medium(_canvas, _bodyFont);
        var style = UIChrome.FindPanel(_canvas.transform, "PartsPanel")?.GetComponent<Image>();
        if (style != null) { _cardSprite = style.sprite; _cardPpu = style.pixelsPerUnitMultiplier; }
        _generator = gameObject.AddComponent<AIDesignGenerator>();
        BuildUI();
        LoadChat();
        UIThemeController.ThemeChanged += Restyle;
    }
    void OnDestroy()
    {
        UIThemeController.ThemeChanged -= Restyle;
        if (_preview != null) Destroy(_preview);
        if (_instance == this) _instance = null;
    }
    void Update()
    {
        if (!IsOpen) return;
        if (Input.GetKeyDown(KeyCode.Escape) && !_busy) Close();
        if (_send != null && !_busy) _send.interactable = CanSend;
        if (_statusDot != null) _statusDot.color = _busy ? new Color32(234, 143, 62, 255) : new Color32(66, 126, 220, 255);
    }
    bool CanSend => _generator != null && (_hasReference || (_prompt != null && !string.IsNullOrWhiteSpace(_prompt.text)));

    public static void Open()
    {
        if (_instance?._panel == null) return;
        UIAppear.Show(_instance._panel.gameObject);
        // Over whatever else is open, as before. The baked modals bring
        // themselves to the front when they are asked a question.
        _instance._panel.SetAsLastSibling();
        _instance.FocusPrompt();
        _instance.StartCoroutine(_instance.CheckService());
    }
    /// <summary>The launcher is a toggle: the button that opens the panel also puts it away.</summary>
    static void Toggle()
    {
        if (_instance?._panel == null) return;
        var appear = _instance._panel.GetComponent<UIAppear>();
        bool showing = IsOpen && (appear == null || !appear.Leaving);
        if (showing && !_instance._busy) _instance.Close();
        else Open();
    }
    void Close()
    {
        if (_panel == null) return;
        // Give the keyboard back to the scene: its shortcuts stand down
        // while a text field has focus.
        if (_prompt != null && EventSystem.current != null &&
            EventSystem.current.currentSelectedGameObject == _prompt.gameObject)
            EventSystem.current.SetSelectedGameObject(null);
        UIAppear.Hide(_panel.gameObject);
    }
    /// <summary>Put the caret in the composer, so the panel can be typed into without a click.</summary>
    void FocusPrompt()
    {
        if (_prompt == null || !_prompt.interactable) return;
        _prompt.Select();
        _prompt.ActivateInputField();
    }
    /// <summary>
    /// The baked modals (Add, and the confirmation) are baked as the last
    /// children of the canvas, and the wiring check holds the scene to it:
    /// a modal with something after it draws beneath that thing. This panel
    /// and its launcher are built at runtime, after them, so they START
    /// slotted in just below rather than appended.
    /// </summary>
    static void PlaceBelowModals(Transform t)
    {
        Transform root = t != null ? t.parent : null;
        if (root == null) return;
        int index = root.childCount;
        foreach (string modal in new[] { "AddBlockDialog", "ConfirmDialog" })
        {
            Transform m = root.Find(modal);
            if (m != null) index = Mathf.Min(index, m.GetSiblingIndex());
        }
        if (t.GetSiblingIndex() < index) index--;
        t.SetSiblingIndex(Mathf.Max(0, index));
    }
    /// <summary>True when the start screen may hand a typed line to the designer.</summary>
    public static bool CanAcceptPrompt => _instance != null && _instance._panel != null &&
        _instance._prompt != null && _instance._generator != null && !_instance._busy;

    /// <summary>The front door: opens the panel and sends the line as the
    /// first turn of a new chat, exactly as if it had been typed here.</summary>
    public static bool SubmitPrompt(string message)
    {
        if (!CanAcceptPrompt) return false;
        message = (message ?? "").Trim();
        if (message.Length == 0 || message.Length > 4000) return false;
        Open();
        _instance.NewChat();
        _instance._prompt.text = message;
        _instance.Send();
        return true;
    }

    // ------------------------------------------------------------------
    // Build
    // ------------------------------------------------------------------

    void BuildUI()
    {
        _launcher = Button(_canvas.transform, "Btn_AIDesign", "AI design", 128, 38, Toggle, true);
        Place((RectTransform)_launcher.transform, 96, 25, 128, 38);
        PlaceBelowModals(_launcher.transform);

        _panel = Rect("AIDesignPanel", _canvas.transform);
        var bg = _panel.gameObject.AddComponent<Image>(); StyleImage(bg, 18f); bg.color = Card;
        float height = Mathf.Clamp(((RectTransform)_canvas.transform).rect.height - 350, 440, 730);
        Place(_panel, 96, 80, PanelWidth, height);
        UiPolish.SoftShadow(_panel);
        UIAppear.Attach(_panel.gameObject);
        PlaceBelowModals(_panel);

        // --- Header: what this is, how it is doing, and the two ways out ---
        _title = Label(_panel, "Title", "Design with AI", 20, Margin, 15, 240, 28, true);
        var close = Button(_panel, "Close", "×", 30, 30, Close);
        Place((RectTransform)close.transform, PanelWidth - 16 - 30, 14, 30, 30);
        close.GetComponentInChildren<TextMeshProUGUI>().fontSize = 17;
        var reset = Button(_panel, "NewChat", "New chat", 86, 30, NewChat);
        Place((RectTransform)reset.transform, PanelWidth - 16 - 30 - 8 - 86, 14, 86, 30);
        _statusDot = UIShape.Create(_panel, "StatusDot", 4f, 0f, new Color32(66, 126, 220, 255));
        Place(_statusDot.rectTransform, Margin, 51, 8, 8);
        _status = Label(_panel, "Status", "Prompt, image, or both", 12, Margin + 15, 45, Inner - 15, 20, false, true);
        _status.textWrappingMode = TextWrappingModes.NoWrap; _status.overflowMode = TextOverflowModes.Ellipsis;
        _status.alignment = TextAlignmentOptions.MidlineLeft;
        _divider = Rect("HeaderRule", _panel).gameObject.AddComponent<Image>();
        _divider.raycastTarget = false;
        Place(_divider.rectTransform, Margin, HeaderHeight - 4, Inner, 1);

        // --- Conversation ---
        var scrollRoot = Rect("Conversation", _panel);
        scrollRoot.anchorMin = new Vector2(0, 0); scrollRoot.anchorMax = new Vector2(1, 1);
        _scroll = scrollRoot.gameObject.AddComponent<ScrollRect>();
        _scroll.horizontal = false; _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.scrollSensitivity = 32;
        var viewport = Rect("Viewport", scrollRoot);
        Stretch(viewport); viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.001f);
        viewport.gameObject.AddComponent<RectMask2D>();
        _content = Rect("Content", viewport);
        _content.anchorMin = new Vector2(0, 1); _content.anchorMax = new Vector2(1, 1); _content.pivot = new Vector2(0.5f, 1);
        _content.sizeDelta = Vector2.zero;
        var column = _content.gameObject.AddComponent<VerticalLayoutGroup>();
        column.padding = new RectOffset(0, 0, 8, 12); column.spacing = 8;
        column.childControlWidth = true; column.childForceExpandWidth = true;
        column.childControlHeight = true; column.childForceExpandHeight = false;
        _content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        _scroll.viewport = viewport; _scroll.content = _content;
        BuildWelcome();
        BuildWorkingRow();

        // --- Reference image, as a chip above the composer ---
        _imageRow = Rect("ReferenceImage", _panel).gameObject;
        var chip = _imageRow.AddComponent<Image>(); StyleImage(chip, 12f); chip.color = Surface; chip.raycastTarget = false;
        _image = Rect("Preview", _imageRow.transform).gameObject.AddComponent<RawImage>();
        Place(_image.rectTransform, 6, 6, 60, 40);
        _image.raycastTarget = false;
        _imageCaption = Label(_imageRow.transform, "Caption", "Reference attached", 12, 76, 8, Inner - 76 - 40, 36, false, true);
        _imageCaption.overflowMode = TextOverflowModes.Ellipsis;
        var remove = Button(_imageRow.transform, "Remove", "×", 28, 28, ClearImage);
        Place((RectTransform)remove.transform, Inner - 28 - 10, 12, 28, 28);
        remove.GetComponentInChildren<TextMeshProUGUI>().fontSize = 16;
        _imageRow.SetActive(false);

        // --- Composer: ONE box that is the text field, with its two buttons
        // inside it. Clicking anywhere in the box puts the caret in the text,
        // and the focus ring goes round the whole box. ---
        _prompt = MakeComposer(_panel, "Prompt", "Describe a design, or attach a reference image…");
        _composer = (RectTransform)_prompt.transform;
        _prompt.onSubmit.AddListener(_ => Send());
        _prompt.onValueChanged.AddListener(_ => LayoutComposer());
        _attach = Button(_composer, "AttachImage", "Attach image", 108, 32, AttachImage);
        Bottom((RectTransform)_attach.transform, 8, 8, 108, 32);
        _send = Button(_composer, "Send", "Generate", 104, 32, Send, true);
        Bottom((RectTransform)_send.transform, Inner - 104 - 8, 8, 104, 32);

        _hint = Label(_panel, "Hint", "Enter to send · Shift+Enter for a new line", 11, 0, 0, Inner, 16, false, true);
        Bottom(_hint.rectTransform, Margin + 2, 48, Inner - 4, 16);
        _hint.textWrappingMode = TextWrappingModes.NoWrap; _hint.alignment = TextAlignmentOptions.MidlineLeft;

        // --- What can be done with the design on screen ---
        _share = Button(_panel, "Share", "Share design", 106, 28, Share);
        Bottom((RectTransform)_share.transform, Margin, 14, 106, 28);
        _reference = Button(_panel, "SaveReference", "Save as reference", 138, 28, () => StartCoroutine(SaveReference()));
        Bottom((RectTransform)_reference.transform, Margin + 106 + 6, 14, 138, 28);
        var undo = Button(_panel, "Undo", "Undo", 62, 28, () => { var h = FindFirstObjectByType<BuildHistory>(); if (h != null) h.Undo(); });
        Bottom((RectTransform)undo.transform, Margin + 106 + 6 + 138 + 6, 14, 62, 28);

        _panel.gameObject.SetActive(false);
        LayoutComposer();
        Restyle();
    }
    /// <summary>
    /// What an empty conversation shows instead of nothing: what this does,
    /// and two things to click — a prompt to start from, and the sample that
    /// costs no credit.
    /// </summary>
    void BuildWelcome()
    {
        _welcome = Rect("Welcome", _content);
        float y = 6;
        Label(_welcome, "Heading", "What would you like to build?", 16, 0, y, Inner, 24, true);
        y += 30;
        y += Paragraph(_welcome, "Intro",
            "Describe a piece of furniture or a room arrangement. Attach a bedroom photo to guide its proportions, layout and colours.",
            13.5f, y, Muted) + 16;
        var tryLabel = Label(_welcome, "Try", "TRY", 10.5f, 0, y, Inner, 14, true);
        tryLabel.characterSpacing = 6; tryLabel.color = Muted;
        y += 20;
        const string example = "A low bed with a tall sage headboard and two cream bedside tables.";
        y += Suggestion("Example", example, y, () => { _prompt.text = example; FocusPrompt(); _prompt.MoveTextEnd(false); }) + 8;
        y += Suggestion("SampleBedroom", "Load the sample bedroom · uses no AI credit", y, LoadSample) + 16;
        y += Paragraph(_welcome, "Then",
            "Then refine it here: ‘Make the headboard lower’ or ‘Change the panels to blue.’ Generated designs use the available modular parts. You can edit every part and undo each generation.",
            12.5f, y, Muted) + 4;
        _welcome.gameObject.AddComponent<LayoutElement>().preferredHeight = y;
    }
    float Paragraph(RectTransform parent, string name, string value, float size, float y, Color color)
    {
        var text = Label(parent, name, value, size, 0, y, Inner, 20, false, true);
        text.color = color;
        float height = Mathf.Ceil(text.GetPreferredValues(value, Inner, 0).y);
        Place(text.rectTransform, 0, y, Inner, height);
        return height;
    }
    /// <summary>A clickable line in the welcome state; returns its height.</summary>
    float Suggestion(string name, string label, float y, UnityEngine.Events.UnityAction action)
    {
        const float padX = 14, padY = 10;
        var rt = Rect(name, _welcome);
        var image = rt.gameObject.AddComponent<Image>(); StyleImage(image, 12f); image.color = Surface;
        var button = rt.gameObject.AddComponent<Button>(); button.targetGraphic = image; button.onClick.AddListener(action);
        UiPolish.HoverTint(button);
        var text = Label(rt, "Label", label, 13.5f, padX, padY, Inner - 2 * padX, 20, false, true);
        float height = Mathf.Ceil(text.GetPreferredValues(label, Inner - 2 * padX, 0).y);
        Place(text.rectTransform, padX, padY, Inner - 2 * padX, height);
        Place(rt, 0, y, Inner, height + 2 * padY);
        return height + 2 * padY;
    }
    void BuildWorkingRow()
    {
        _working = Rect("Working", _content);
        _working.gameObject.AddComponent<LayoutElement>().preferredHeight = 32;
        var bubble = Rect("Bubble", _working);
        var image = bubble.gameObject.AddComponent<Image>(); StyleImage(image, 14f); image.color = Surface; image.raycastTarget = false;
        Place(bubble, 0, 0, 62, 32);
        _dots = UIWorkingDots.Create(bubble, Ink, 7f);
        var dots = (RectTransform)_dots.transform;
        dots.anchorMin = dots.anchorMax = new Vector2(0, 0.5f);
        dots.anchoredPosition = new Vector2(15, -1);
        _working.gameObject.SetActive(false);
    }

    // ------------------------------------------------------------------
    // Layout that changes: the composer grows with what is typed
    // ------------------------------------------------------------------

    void LayoutComposer()
    {
        if (_composer == null || _prompt == null || _prompt.textComponent == null) return;
        // Measure with a closing character, so a trailing new line already
        // has its row before anything is typed on it.
        float textWidth = Inner - 28;
        float needed = _prompt.textComponent.GetPreferredValues(_prompt.text + "|", textWidth, 0).y;
        float textHeight = Mathf.Clamp(Mathf.Ceil(needed), ComposerMinText, ComposerMaxText);
        float composerHeight = textHeight + ComposerBar + 12;
        Bottom(_composer, Margin, ComposerBottom, Inner, composerHeight);

        float top = ComposerBottom + composerHeight + 8;
        bool reference = _imageRow != null && _imageRow.activeSelf;
        if (_imageRow != null) Bottom((RectTransform)_imageRow.transform, Margin, top, Inner, ReferenceRow - 8);
        if (reference) top += ReferenceRow;

        var scroll = (RectTransform)_scroll.transform;
        scroll.offsetMin = new Vector2(Margin, top);
        scroll.offsetMax = new Vector2(-Margin, -HeaderHeight);
    }
    void ScrollToEnd()
    {
        if (_scrolling != null) StopCoroutine(_scrolling);
        if (isActiveAndEnabled) _scrolling = StartCoroutine(ScrollRoutine());
    }
    IEnumerator ScrollRoutine()
    {
        yield return null;   // the new row is laid out on this frame's canvas update
        float from = _scroll.verticalNormalizedPosition;
        for (float t = 0; t < 1f; t += UIMotion.DeltaTime / 0.24f)
        {
            _scroll.verticalNormalizedPosition = Mathf.Lerp(from, 0f, UIMotion.EaseOut(t));
            yield return null;
        }
        _scroll.verticalNormalizedPosition = 0f;
        _scrolling = null;
    }

    // ------------------------------------------------------------------
    // Service, reference image, turns
    // ------------------------------------------------------------------

    IEnumerator CheckService()
    {
        if (_busy) yield break;
        yield return AIDemoService.Request<AIDemoService.Health>("/health", null, (h, e) =>
        {
            if (!_busy) _status.text = e != null ? "Service offline · start the local demo service"
                : h.aiConfigured ? "Ready · describe what you want to build" : "Sharing ready · AI key setup needed on the service";
        }, 5);
    }
    void AttachImage()
    {
        if (_busy) return;
        string path;
        try { path = AIImageInput.Pick(); }
        catch (Exception)
        { Append("APP", "Windows could not open the image picker. Close any open file dialog and try again."); return; }
        if (string.IsNullOrEmpty(path)) { FocusPrompt(); return; }
        if (!AIImageInput.Load(path, out var preview, out var encoded, out var error))
        { Append("APP", error); return; }
        if (_preview != null) Destroy(_preview);
        _preview = preview; _imageBase64 = encoded; _image.texture = preview; _clearImage = false; _hasReference = true;
        _image.enabled = true;
        float ratio = (float)preview.width / preview.height;
        float width = Mathf.Min(60, 40 * ratio);
        Place(_image.rectTransform, 6 + (60 - width) / 2, 6 + (40 - width / ratio) / 2, width, width / ratio);
        _imageCaption.text = Path.GetFileName(path) + "\nUsed when you generate.";
        _imageRow.SetActive(true); LayoutComposer();
        _status.text = "Reference ready · add a prompt or press Generate";
        FocusPrompt();
    }
    void ClearImage()
    {
        if (_busy) return;
        if (_preview != null) Destroy(_preview);
        _preview = null; _imageBase64 = null; _image.texture = null;
        _clearImage = true; _hasReference = false;
        _imageRow.SetActive(false); LayoutComposer();
        SaveChat();
    }
    void NewChat()
    {
        if (_busy) return;
        _conversation = null; _transcriptText = ""; _design = null; _lastCode = null;
        ClearImage(); ShowWelcome(); SaveChat();
        if (IsOpen) FocusPrompt();
    }
    /// <summary>An empty conversation: every bubble goes and the welcome returns.</summary>
    void ShowWelcome()
    {
        foreach (Bubble bubble in _bubbles) if (bubble.row != null) Destroy(bubble.row.gameObject);
        _bubbles.Clear();
        if (_welcome != null) _welcome.gameObject.SetActive(true);
        if (_scroll != null) _scroll.verticalNormalizedPosition = 1f;
    }
    void LoadSample()
    {
        if (_busy) return;
        NewChat();
        StartCoroutine(SampleRoutine());
    }
    IEnumerator SampleRoutine()
    {
        SetBusy(true, "Building the sample bedroom…");
        DesignBuildReport report = null;
        _generator.Generate(AIDesignGenerator.SampleBedroom(), r => report = r);
        while (report == null && _generator != null && _generator.IsRunning) yield return null;
        if (report == null || !report.success)
        { Append("APP", report?.message ?? "The sample could not be assembled."); SetBusy(false, "Sample unavailable"); yield break; }
        _design = report.normalizedSpec; _lastCode = CaptureCode();
        Append("APP", "Loaded the authored sample bedroom. This preview uses no API credit. Every part is editable; Undo restores your previous design.\n\n" + report.message);
        SetBusy(false, "Sample ready · edit, share, or refine it"); SaveChat();
    }
    void Send()
    {
        if (_busy || _generator == null) return;
        string message = _prompt.text.Trim();
        if (message.Length == 0 && !_hasReference) return;
        if (message.Length > 4000) { Append("APP", "Please shorten the prompt to 4,000 characters."); return; }
        if (message.Length == 0) message = "Create a modular design closely inspired by this image. Match its visible furniture layout, proportions and colours.";
        _prompt.text = "";
        // The composer keeps the keyboard: the next refinement is typed
        // without a click. Clicking the scene still takes it back.
        FocusPrompt();
        Append("YOU", message);
        StartCoroutine(SendRoutine(message));
    }
    IEnumerator SendRoutine(string message)
    {
        SetBusy(true, "Reading the reference and planning your design…");
        string before = CaptureCode();
        var request = new AIDemoService.ChatRequest
        {
            message = message, imageBase64 = _imageBase64, imageMime = "image/jpeg",
            conversationId = _conversation, currentDesign = before == _lastCode ? _design : null,
            currentDesignIsAuthoritative = true, currentStructure = DescribeCurrent(),
            clearImage = _clearImage, renderBase64 = _design != null ? CaptureRender() : null, renderMime = "image/jpeg"
        };
        AIDemoService.ChatResponse response = null; string error = null;
        yield return AIDemoService.Request<AIDemoService.ChatResponse>("/v1/chat", request, (r, e) => { response = r; error = e; }, 180);
        if (error != null) { Append("APP", error); SetBusy(false, "Could not generate · your structure is unchanged"); yield break; }
        if (response == null || !Guid.TryParse(response.conversationId, out _))
        { Append("APP", "The design service returned an incomplete response. Your structure is unchanged."); SetBusy(false, "Could not read the response"); yield break; }
        _clearImage = false;
        _conversation = response.conversationId;
        if (response.design == null || response.design.objects == null || response.design.objects.Length == 0)
        { Append("DESIGNER", response.message); SetBusy(false, "Add a little more detail"); SaveChat(); yield break; }
        if (CaptureCode() != before)
        {
            Append("APP", "The scene changed while the design was being prepared. Send the request again to use your latest edits; nothing has been replaced.");
            SetBusy(false, "Scene changed · generation not applied"); SaveChat(); yield break;
        }
        _status.text = "Assembling parts and checking connections…";
        DesignBuildReport report = null;
        _generator.Generate(response.design, r => report = r);
        while (report == null && _generator != null && _generator.IsRunning) yield return null;
        if (report == null || !report.success)
        {
            Append("APP", report?.message ?? "The design could not be assembled. Your previous structure has been retained.");
            SetBusy(false, "Could not assemble this variation"); yield break;
        }
        _design = report.normalizedSpec; _lastCode = CaptureCode();
        var answer = new StringBuilder(response.message ?? _design.summary ?? "Your design is ready.");
        answer.Append("\n\n").Append(report.beamCount).Append(" frame parts · ").Append(report.panelCount).Append(" panels");
        if (report.warnings.Count > 0) answer.Append("\n").Append(string.Join("\n", report.warnings.GetRange(0, Mathf.Min(5, report.warnings.Count))));
        Append("DESIGNER", answer.ToString());
        SetBusy(false, "Ready · refine the design or save it"); SaveChat();
    }
    string CaptureCode()
    {
        try { return CurrentProject.CaptureCode(_build, out _); }
        catch { return null; }
    }
    string CaptureRender()
    {
        Texture2D texture = null;
        try
        {
            texture = ThumbnailCapture.Plain(Camera.main, 1200, 800);
            return texture != null ? Convert.ToBase64String(texture.EncodeToJPG(85)) : null;
        }
        catch { return null; }
        finally { if (texture != null) Destroy(texture); }
    }
    string DescribeCurrent()
    {
        try
        {
            var model = ConfigurationCapture.Capture(_build);
            var sb = new StringBuilder();
            sb.Append("Live scene: ").Append(model.Beams.Count).Append(" beams, ").Append(model.Panels.Count).Append(" panels. ");
            sb.Append("Palette panels ").Append(FinishStyle.IdOf(model.BasePanelSwatch)).Append("; frames ").Append(FinishStyle.IdOf(model.BaseDressingSwatch)).Append(". ");
            foreach (var group in model.ColorGroups) sb.Append("Colour group ").Append(group.Group).Append(' ').Append(group.Name).Append('=').Append(FinishStyle.IdOf(group.Swatch)).Append("; ");
            if (_lastCode != null && CaptureCode() != _lastCode) sb.Append("The user has manually edited the scene since generation. Respect these live measurements and colours when interpreting their request. ");
            foreach (var beam in model.Beams)
            {
                if (sb.Length > 18000) break;
                sb.Append("Part ").Append(beam.PartCode).Append(" at mm ").Append(beam.XMm).Append(',').Append(beam.YMm).Append(',').Append(beam.ZMm).Append(" rotation ").Append(beam.OrientIndex).Append("; ");
            }
            foreach (var panel in model.Panels)
            {
                if (sb.Length > 19500) break;
                sb.Append("Panel at mm ").Append(panel.XMm).Append(',').Append(panel.YMm).Append(',').Append(panel.ZMm)
                    .Append(" colour ").Append(FinishStyle.IdOf(panel.Color.Swatch)).Append(" group ").Append(panel.Color.Group).Append("; ");
            }
            return sb.ToString();
        }
        catch { return ""; }
    }
    void Share()
    {
        if (_busy) return;
        string code = CaptureCode();
        if (string.IsNullOrWhiteSpace(code)) { Append("APP", "Build a design before sharing it."); return; }
        FindFirstObjectByType<ConfigurationCodeUI>()?.ShowShareDialog(_design?.title ?? "Design", code);
    }
    IEnumerator SaveReference()
    {
        if (_busy) yield break;
        string code = CaptureCode();
        if (string.IsNullOrWhiteSpace(code)) { Append("APP", "Build a design before saving a reference."); yield break; }
        SetBusy(true, "Saving this reference…");
        Texture2D thumb = ThumbnailCapture.Plain(Camera.main);
        string encoded = thumb != null ? Convert.ToBase64String(thumb.EncodeToPNG()) : null;
        if (thumb != null) Destroy(thumb);
        yield return AIDemoService.Save(new AIDemoService.SaveRequest
        {
            code = code, name = _design?.title ?? CurrentProject.DisplayName,
            description = _design?.summary ?? "A user-created modular structure.", isExample = true,
            thumbnailBase64 = encoded, design = code == _lastCode ? _design : null, currentStructure = DescribeCurrent()
        }, (result, error) =>
        {
            Append("APP", error ?? ("Reference saved: " + result.shareId + ". Future requests can use its design details."));
        });
        SetBusy(false, "Ready");
    }
    void SetBusy(bool value, string text)
    {
        _busy = value; _status.text = text;
        _send.interactable = !value && CanSend;
        _attach.interactable = _share.interactable = _reference.interactable = !value;
        _send.GetComponentInChildren<TextMeshProUGUI>().text = value ? "Working…" : "Generate";
        if (_working != null)
        {
            _working.gameObject.SetActive(value);
            _working.SetAsLastSibling();
            if (value) ScrollToEnd();
        }
    }
    void Append(string who, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        _transcriptText += (_transcriptText.Length > 0 ? "\n\n" : "") + who + "\n" + text;
        if (_transcriptText.Length > 40000) _transcriptText = _transcriptText.Substring(_transcriptText.Length - 40000);
        AddBubble(who, text);
        SaveChat();
    }
    /// <summary>
    /// One turn, as its own bubble. Yours sit on the right in the accent
    /// colour; the designer's on the left; the app's own notes (a sample
    /// loaded, a request that failed) are outlined rather than filled, so a
    /// status is never mistaken for something the designer said.
    /// </summary>
    void AddBubble(string who, string text)
    {
        if (_content == null) return;
        if (_welcome != null) _welcome.gameObject.SetActive(false);
        const float padX = 13, padY = 9;
        bool mine = who == "YOU", note = who == "APP";

        var row = Rect("Turn_" + who, _content);
        var bubbleRt = Rect("Bubble", row);
        var fill = bubbleRt.gameObject.AddComponent<Image>(); StyleImage(fill, 14f); fill.raycastTarget = false;
        var label = Label(bubbleRt, "Text", text, note ? 13.5f : 14.5f, padX, padY, BubbleMaxText, 20, false, true);
        // What was said is the content of this panel: a step heavier than the
        // captions round it, so it reads at a glance on the grey.
        if (_turnFont != null) label.font = _turnFont;
        Vector2 size = label.GetPreferredValues(text, BubbleMaxText, 0);
        float width = Mathf.Min(BubbleMaxText, Mathf.Ceil(size.x) + 1), height = Mathf.Ceil(size.y);
        Place(label.rectTransform, padX, padY, width, height);

        float corner = mine ? 1 : 0;
        bubbleRt.anchorMin = bubbleRt.anchorMax = bubbleRt.pivot = new Vector2(corner, 1);
        bubbleRt.anchoredPosition = Vector2.zero;
        bubbleRt.sizeDelta = new Vector2(width + 2 * padX, height + 2 * padY);
        row.gameObject.AddComponent<LayoutElement>().preferredHeight = bubbleRt.sizeDelta.y;

        var bubble = new Bubble { who = who, row = row, fill = fill, text = label };
        if (note) bubble.outline = UIShape.Create(bubbleRt, "Outline", 14f, 1f, Color.clear);
        Paint(bubble);
        _bubbles.Add(bubble);
        while (_bubbles.Count > MaxBubbles)
        {
            if (_bubbles[0].row != null) Destroy(_bubbles[0].row.gameObject);
            _bubbles.RemoveAt(0);
        }

        // It grows out of the side it belongs to — once, when it is said, not
        // again each time the panel is opened.
        UIAppear.Attach(bubbleRt.gameObject, 0.9f, 0.2f).once = true;
        if (_working != null) _working.SetAsLastSibling();
        ScrollToEnd();
    }
    void Paint(Bubble bubble)
    {
        bool mine = bubble.who == "YOU", note = bubble.who == "APP";
        bubble.fill.color = mine ? Accent : note ? Card : Surface;
        bubble.text.color = mine ? Color.white : Ink;
        if (bubble.outline != null) bubble.outline.color = new Color(Ink.r, Ink.g, Ink.b, 0.16f);
    }
    string ChatPath => Path.Combine(Application.persistentDataPath, "AIDesignChat.json");
    void SaveChat()
    {
        try { File.WriteAllText(ChatPath, JsonUtility.ToJson(new SavedChat { conversation = _conversation, transcript = _transcriptText, lastCode = _lastCode, design = _design, hasReference = _hasReference && !string.IsNullOrEmpty(_conversation), clearImage = _clearImage })); }
        catch { }
    }
    /// <summary>Every launch starts a new conversation with no reference photo.
    /// Only the link between the scene and the last generated design is kept,
    /// so "make the headboard lower" still works on a design built last time.
    /// A previous chat's photo used to stay attached, almost out of sight, and
    /// steered every later request toward that photo.</summary>
    void LoadChat()
    {
        try
        {
            if (File.Exists(ChatPath))
            {
                var saved = JsonUtility.FromJson<SavedChat>(File.ReadAllText(ChatPath));
                _design = saved.design; _lastCode = saved.lastCode;
            }
        }
        catch { }
        _conversation = null; _transcriptText = ""; _hasReference = false; _clearImage = false;
        ShowWelcome();
    }

    // ------------------------------------------------------------------
    // Style
    // ------------------------------------------------------------------

    void Restyle()
    {
        if (_panel == null) return;
        _panel.GetComponent<Image>().color = Card;
        _title.color = Ink;
        _status.color = Muted;
        _hint.color = Muted;
        _imageCaption.color = Ink;
        _divider.color = new Color(Ink.r, Ink.g, Ink.b, 0.10f);
        _composer.GetComponent<Image>().color = Surface;
        _imageRow.GetComponent<Image>().color = Surface;
        _prompt.textComponent.color = Ink;
        if (_prompt.placeholder is TMP_Text hint) hint.color = Muted;
        _prompt.caretColor = Ink;
        _prompt.selectionColor = new Color(Accent.r, Accent.g, Accent.b, .25f);
        if (_dots != null) _dots.SetColor(Ink);
        foreach (var button in _panel.GetComponentsInChildren<Button>(true))
        {
            // The composer is grey, so its quiet button is the card colour;
            // everywhere else a quiet button is the grey.
            bool primary = button == _send, inComposer = button.transform.parent == _composer;
            button.GetComponent<Image>().color = primary ? Accent : inComposer ? Card : Surface;
            button.GetComponentInChildren<TextMeshProUGUI>().color = primary ? Color.white : Ink;
        }
        foreach (Bubble bubble in _bubbles) if (bubble.row != null) Paint(bubble);
        var launcherLabel = _launcher != null ? _launcher.GetComponentInChildren<TextMeshProUGUI>() : null;
        if (_launcher != null) _launcher.GetComponent<Image>().color = Accent;
        if (launcherLabel != null) launcherLabel.color = Color.white;
    }
    /// <summary>The house card sprite, at a corner radius in canvas units.</summary>
    void StyleImage(Image image, float radius = 0f)
    {
        if (_cardSprite == null) return;
        image.sprite = _cardSprite; image.type = Image.Type.Sliced;
        // A sliced sprite's corner is its border, in canvas units, divided by
        // this multiplier (50 units for the builder's rounded sprite: see
        // ConfiguratorUIBuilder.Panel). A pill asks for half its height.
        float corner = _cardSprite.border.x * _canvas.referencePixelsPerUnit / Mathf.Max(0.01f, _cardSprite.pixelsPerUnit);
        image.pixelsPerUnitMultiplier = radius > 0f && corner > 0f ? corner / radius : _cardPpu;
    }
    RectTransform Rect(string name, Transform parent)
    {
        var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
        rt.SetParent(parent, false); return rt;
    }
    static void Stretch(RectTransform rt) { rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one; rt.offsetMin = rt.offsetMax = Vector2.zero; }
    static void Place(RectTransform rt, float x, float y, float w, float h)
    { rt.anchorMin = rt.anchorMax = new Vector2(0, 1); rt.pivot = new Vector2(0, 1); rt.anchoredPosition = new Vector2(x, -y); rt.sizeDelta = new Vector2(w, h); }
    static void Bottom(RectTransform rt, float x, float y, float w, float h)
    { rt.anchorMin = rt.anchorMax = Vector2.zero; rt.pivot = Vector2.zero; rt.anchoredPosition = new Vector2(x, y); rt.sizeDelta = new Vector2(w, h); }
    /// <summary>
    /// <paramref name="body"/> sets running text in the regular weight. The
    /// font borrowed from the scene is the SemiBold the buttons use, which is
    /// right for a title or a label and heavy for a paragraph.
    /// </summary>
    TextMeshProUGUI Label(Transform parent, string name, string value, float size, float x, float y, float width, float height, bool bold = false, bool body = false)
    {
        var rt = Rect(name, parent); Place(rt, x, y, width, height);
        var text = rt.gameObject.AddComponent<TextMeshProUGUI>(); text.font = body ? _bodyFont : _font; text.text = value;
        text.fontSize = size; text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.color = Ink; text.richText = false; text.raycastTarget = false; text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }
    Button Button(Transform parent, string name, string label, float width, float height, UnityEngine.Events.UnityAction action, bool primary = false)
    {
        var rt = Rect(name, parent); rt.sizeDelta = new Vector2(width, height);
        // Every button here is a pill: its corner is half its height.
        var image = rt.gameObject.AddComponent<Image>(); StyleImage(image, height * 0.5f); image.color = primary ? Accent : Surface;
        var button = rt.gameObject.AddComponent<Button>(); button.targetGraphic = image; button.onClick.AddListener(action);
        UiPolish.HoverTint(button);
        var text = Label(rt, "Label", label, 12.5f, 5, 0, width - 10, height); text.alignment = TextAlignmentOptions.Center;
        Stretch(text.rectTransform);
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.color = primary ? Color.white : Ink; return button;
    }
    TMP_InputField MakeComposer(Transform parent, string name, string placeholder)
    {
        var rt = Rect(name, parent); var image = rt.gameObject.AddComponent<Image>(); StyleImage(image, 14f); image.color = Surface;
        var input = UIComposerInput.Create(rt.gameObject);
        // The text sits above the composer's own button row.
        var viewport = Rect("Viewport", rt); Stretch(viewport); viewport.offsetMin = new Vector2(14, ComposerBar + 2); viewport.offsetMax = new Vector2(-14, -10);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = Label(viewport, "Text", "", 15, 0, 0, 362, 80, false, true); Stretch(text.rectTransform);
        if (_turnFont != null) text.font = _turnFont;
        var hint = Label(viewport, "Placeholder", placeholder, 14, 0, 0, 362, 80, false, true); Stretch(hint.rectTransform); hint.color = Muted;
        input.targetGraphic = image;
        input.textViewport = viewport; input.textComponent = text; input.placeholder = hint;
        input.characterLimit = 4000;
        return input;
    }
}
