using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>A runtime feature of the shipped player, using bounded design data from the application service.</summary>
public sealed class AIDesignChatUI : MonoBehaviour
{
    static AIDesignChatUI _instance;
    public static bool IsOpen => _instance != null && _instance._panel != null && _instance._panel.gameObject.activeSelf;
    public static DesignSpec CurrentDesign => _instance != null && _instance._lastCode != null &&
        _instance.CaptureCode() == _instance._lastCode ? _instance._design : null;
    public static DesignSpec CurrentDesignForCode(string code) => _instance != null &&
        !string.IsNullOrEmpty(code) && code == _instance._lastCode ? _instance._design : null;
    Canvas _canvas;
    TMP_FontAsset _font;
    Sprite _cardSprite;
    float _cardPpu = 1f;
    RectTransform _panel;
    TextMeshProUGUI _transcript, _status, _imageCaption;
    TMP_InputField _prompt;
    ScrollRect _scroll;
    RawImage _image;
    GameObject _imageRow;
    Button _send, _attach, _share, _reference;
    Texture2D _preview;
    string _imageBase64, _conversation, _transcriptText = "", _lastCode;
    DesignSpec _design;
    BuildController _build;
    AIDesignGenerator _generator;
    bool _busy, _clearImage, _hasReference;
    [Serializable] sealed class SavedChat { public string conversation, transcript, lastCode; public DesignSpec design; public bool hasReference, clearImage; }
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
        if (Input.GetKeyDown(KeyCode.Escape) && !_busy) _panel.gameObject.SetActive(false);
        if (_prompt != null && _prompt.isFocused && (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) && Input.GetKeyDown(KeyCode.Return)) Send();
    }
    public static void Open()
    {
        if (_instance?._panel == null) return;
        _instance._panel.gameObject.SetActive(true);
        _instance._panel.SetAsLastSibling();
        _instance.StartCoroutine(_instance.CheckService());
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
    void BuildUI()
    {
        var launcher = Button(_canvas.transform, "Btn_AIDesign", "AI design", 128, 38, Open, true);
        Place((RectTransform)launcher.transform, 96, 25, 128, 38);
        _panel = Rect("AIDesignPanel", _canvas.transform);
        var bg = _panel.gameObject.AddComponent<Image>(); StyleImage(bg); bg.color = Card;
        float height = Mathf.Clamp(((RectTransform)_canvas.transform).rect.height - 350, 440, 730);
        Place(_panel, 96, 80, 430, height);
        Label(_panel, "Title", "Design with AI", 22, 20, 18, 310, 30, true);
        var close = Button(_panel, "Close", "Close", 65, 30, () => _panel.gameObject.SetActive(false));
        Place((RectTransform)close.transform, 345, 18, 65, 30);
        _status = Label(_panel, "Status", "Prompt, image, or both", 12, 20, 52, 260, 22);
        _status.textWrappingMode = TextWrappingModes.NoWrap; _status.overflowMode = TextOverflowModes.Ellipsis;
        var sample = Button(_panel, "SampleBedroom", "Sample bedroom", 125, 26, LoadSample);
        Place((RectTransform)sample.transform, 285, 50, 125, 26);

        _imageRow = Rect("ReferenceImage", _panel).gameObject;
        Place((RectTransform)_imageRow.transform, 20, 81, 390, 116);
        _image = Rect("Preview", _imageRow.transform).gameObject.AddComponent<RawImage>();
        Place(_image.rectTransform, 0, 0, 145, 108);
        _image.raycastTarget = false;
        _imageCaption = Label(_imageRow.transform, "Caption", "Reference attached", 12, 160, 8, 210, 46);
        var remove = Button(_imageRow.transform, "Remove", "Remove image", 126, 30, ClearImage);
        Place((RectTransform)remove.transform, 160, 66, 126, 30);
        _imageRow.SetActive(false);

        var scrollRoot = Rect("Conversation", _panel);
        scrollRoot.anchorMin = new Vector2(0, 0); scrollRoot.anchorMax = new Vector2(1, 1);
        scrollRoot.offsetMin = new Vector2(20, 210); scrollRoot.offsetMax = new Vector2(-20, -84);
        _scroll = scrollRoot.gameObject.AddComponent<ScrollRect>();
        _scroll.horizontal = false; _scroll.movementType = ScrollRect.MovementType.Clamped;
        var viewport = Rect("Viewport", scrollRoot);
        Stretch(viewport); viewport.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.001f);
        viewport.gameObject.AddComponent<RectMask2D>();
        var content = Rect("Content", viewport);
        content.anchorMin = new Vector2(0, 1); content.anchorMax = new Vector2(1, 1); content.pivot = new Vector2(0.5f, 1);
        content.sizeDelta = Vector2.zero;
        _transcript = content.gameObject.AddComponent<TextMeshProUGUI>();
        _transcript.font = _font; _transcript.fontSize = 15; _transcript.color = Ink;
        _transcript.richText = false; _transcript.textWrappingMode = TextWrappingModes.Normal;
        _transcript.raycastTarget = false; _transcript.margin = new Vector4(0, 4, 10, 10);
        content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
        _scroll.viewport = viewport; _scroll.content = content;

        _prompt = MakeInput(_panel, "Prompt", "Describe a design, or attach a reference image…");
        Bottom((RectTransform)_prompt.transform, 20, 100, 390, 96);
        _attach = Button(_panel, "AttachImage", "Attach image", 124, 36, AttachImage);
        Bottom((RectTransform)_attach.transform, 20, 54, 124, 36);
        _send = Button(_panel, "Send", "Generate", 126, 36, Send, true);
        Bottom((RectTransform)_send.transform, 284, 54, 126, 36);
        var reset = Button(_panel, "NewChat", "New chat", 118, 36, NewChat);
        Bottom((RectTransform)reset.transform, 154, 54, 118, 36);
        _share = Button(_panel, "Share", "Share design", 126, 30, Share);
        Bottom((RectTransform)_share.transform, 20, 12, 126, 30);
        _reference = Button(_panel, "SaveReference", "Save as reference", 170, 30, () => StartCoroutine(SaveReference()));
        Bottom((RectTransform)_reference.transform, 156, 12, 170, 30);
        var undo = Button(_panel, "Undo", "Undo", 74, 30, () => { var h = FindFirstObjectByType<BuildHistory>(); if (h != null) h.Undo(); });
        Bottom((RectTransform)undo.transform, 336, 12, 74, 30);
        _panel.gameObject.SetActive(false);
        Restyle();
    }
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
        if (string.IsNullOrEmpty(path)) return;
        if (!AIImageInput.Load(path, out var preview, out var encoded, out var error))
        { Append("APP", error); return; }
        if (_preview != null) Destroy(_preview);
        _preview = preview; _imageBase64 = encoded; _image.texture = preview; _clearImage = false; _hasReference = true;
        _image.enabled = true;
        float ratio = (float)preview.width / preview.height;
        float width = Mathf.Min(145, 108 * ratio);
        Place(_image.rectTransform, (145 - width) / 2, 0, width, width / ratio);
        _imageCaption.text = Path.GetFileName(path) + "\nUsed when you generate.";
        _imageRow.SetActive(true); LayoutTranscript();
        _status.text = "Reference ready · add a prompt or press Generate";
    }
    void ClearImage()
    {
        if (_busy) return;
        if (_preview != null) Destroy(_preview);
        _preview = null; _imageBase64 = null; _image.texture = null;
        _clearImage = true; _hasReference = false;
        _imageRow.SetActive(false); LayoutTranscript();
        SaveChat();
    }
    void LayoutTranscript()
    {
        var rt = (RectTransform)_scroll.transform;
        rt.offsetMax = new Vector2(-20, _imageRow.activeSelf ? -207 : -84);
    }
    void NewChat()
    {
        if (_busy) return;
        _conversation = null; _transcriptText = ""; _design = null; _lastCode = null;
        ClearImage(); ShowWelcome(); SaveChat();
    }
    void ShowWelcome()
    {
        _transcript.text = "Describe a piece of furniture or a room arrangement. Attach a bedroom photo to guide its proportions, layout and colours.\n\nTry: ‘A low bed with a tall sage headboard and two cream bedside tables.’\n\nThen refine it here: ‘Make the headboard lower’ or ‘Change the panels to blue.’\n\nGenerated designs use the available modular parts. You can edit every part and undo each generation.";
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
        EventSystem.current?.SetSelectedGameObject(null);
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
        _send.interactable = _attach.interactable = _share.interactable = _reference.interactable = !value;
        _send.GetComponentInChildren<TextMeshProUGUI>().text = value ? "Working…" : "Generate";
    }
    void Append(string who, string text)
    {
        if (string.IsNullOrEmpty(text)) return;
        _transcriptText += (_transcriptText.Length > 0 ? "\n\n" : "") + who + "\n" + text;
        if (_transcriptText.Length > 40000) _transcriptText = _transcriptText.Substring(_transcriptText.Length - 40000);
        _transcript.text = _transcriptText;
        Canvas.ForceUpdateCanvases(); _scroll.verticalNormalizedPosition = 0;
        SaveChat();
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
    void Restyle()
    {
        if (_panel == null) return;
        _panel.GetComponent<Image>().color = Card;
        foreach (var text in _panel.GetComponentsInChildren<TextMeshProUGUI>(true)) text.color = Ink;
        _status.color = Muted;
        _prompt.GetComponent<Image>().color = Surface;
        if (_prompt.placeholder is TMP_Text hint) hint.color = Muted;
        _prompt.caretColor = Ink;
        _prompt.selectionColor = new Color(Accent.r, Accent.g, Accent.b, .25f);
        foreach (var button in _panel.GetComponentsInChildren<Button>(true))
        {
            bool primary = button == _send;
            button.GetComponent<Image>().color = primary ? Accent : Surface;
            button.GetComponentInChildren<TextMeshProUGUI>().color = primary ? Color.white : Ink;
        }
    }
    void StyleImage(Image image)
    {
        if (_cardSprite == null) return;
        image.sprite = _cardSprite; image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = _cardPpu;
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
    TextMeshProUGUI Label(Transform parent, string name, string value, float size, float x, float y, float width, float height, bool bold = false)
    {
        var rt = Rect(name, parent); Place(rt, x, y, width, height);
        var text = rt.gameObject.AddComponent<TextMeshProUGUI>(); text.font = _font; text.text = value;
        text.fontSize = size; text.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
        text.color = Ink; text.richText = false; text.raycastTarget = false; text.textWrappingMode = TextWrappingModes.Normal;
        return text;
    }
    Button Button(Transform parent, string name, string label, float width, float height, UnityEngine.Events.UnityAction action, bool primary = false)
    {
        var rt = Rect(name, parent); rt.sizeDelta = new Vector2(width, height);
        var image = rt.gameObject.AddComponent<Image>(); StyleImage(image); image.color = primary ? Accent : Surface;
        var button = rt.gameObject.AddComponent<Button>(); button.targetGraphic = image; button.onClick.AddListener(action);
        var text = Label(rt, "Label", label, 13, 5, 0, width - 10, height); text.alignment = TextAlignmentOptions.Center;
        text.color = primary ? Color.white : Ink; return button;
    }
    TMP_InputField MakeInput(Transform parent, string name, string placeholder)
    {
        var rt = Rect(name, parent); var image = rt.gameObject.AddComponent<Image>(); StyleImage(image); image.color = Surface;
        var input = rt.gameObject.AddComponent<TMP_InputField>();
        var viewport = Rect("Viewport", rt); Stretch(viewport); viewport.offsetMin = new Vector2(12, 8); viewport.offsetMax = new Vector2(-12, -8);
        viewport.gameObject.AddComponent<RectMask2D>();
        var text = Label(viewport, "Text", "", 15, 0, 0, 366, 80); Stretch(text.rectTransform); text.richText = false;
        var hint = Label(viewport, "Placeholder", placeholder, 14, 0, 0, 366, 80); Stretch(hint.rectTransform); hint.color = Muted;
        input.textViewport = viewport; input.textComponent = text; input.placeholder = hint;
        input.lineType = TMP_InputField.LineType.MultiLineNewline; input.characterLimit = 4000; input.richText = false;
        return input;
    }
}
