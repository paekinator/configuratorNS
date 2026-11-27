using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The Design palette popover: two swatch rows ("Panels", "Veneers &amp;
/// caps") that set the open design's palette pair (<see cref="FinishStyle"/>).
/// Every part without a colour of its own wears the pair; each pick is one
/// undo step and travels in the design code, and it also becomes the
/// user's preferred palette for new designs. Opened from the Colours card
/// in the Parts row. In Space there is no palette to edit — a placed design
/// carries its colours frozen in — so opening it there shows the colour
/// groups panel instead.
///
/// Built at runtime in the house style: it adopts the PartsPanel's card
/// sprite and font, docks flush above the band, and registers its surfaces
/// with the theme controller so dark mode restyles it like every other
/// panel.
/// </summary>
public class FinishPaletteUI : MonoBehaviour
{
    const float PanelWidth = 340f;
    const float PanelHeight = 420f;
    const float Margin = 18f;

    static FinishPaletteUI _instance;

    Canvas _canvas;
    UIThemeController _theme;
    Sprite _cardSprite;
    float _cardPpu = 1f;
    TMP_FontAsset _font;

    RectTransform _panel;
    TextMeshProUGUI _materialNote;
    TMP_InputField _panelHex, _dressingHex;
    readonly System.Collections.Generic.Dictionary<string, Image> _panelRings =
        new System.Collections.Generic.Dictionary<string, Image>();
    readonly System.Collections.Generic.Dictionary<string, Image> _dressingRings =
        new System.Collections.Generic.Dictionary<string, Image>();

    Color Ink => _theme != null ? Palette.ink : new Color(0.149f, 0.133f, 0.118f);
    Color Surface => _theme != null ? Palette.surface : new Color(0.953f, 0.937f, 0.914f);
    Color CardColor => _theme != null ? Palette.card : Color.white;
    Color Muted => _theme != null ? Palette.muted : new Color(0.561f, 0.533f, 0.502f);
    Color Accent => _theme != null ? Palette.accent : new Color(0.851f, 0.424f, 0.278f);
    UIThemeController.Palette Palette => _theme.IsDark ? _theme.dark : _theme.light;

    // ------------------------------------------------------------------
    // Entry
    // ------------------------------------------------------------------

    public static void Toggle()
    {
        // Space edits only the colour groups a design's maker preset; the
        // palette belongs to the open design in Design mode. Every door to
        // this popover leads to the groups panel there.
        if (SpaceModeController.Active)
        {
            PartColorPopover.Open();
            return;
        }

        if (_instance == null)
        {
            var canvas = Object.FindFirstObjectByType<Canvas>();
            if (canvas == null)
                return;
            // A RectTransform host, stretched over the canvas. The host used
            // to be a plain Transform sitting at the canvas centre, so the
            // panel's bottom-left anchor measured from the MIDDLE of the
            // screen: any position meant as "above the dock" landed half a
            // screen too high and the top of the panel was cut off.
            var go = new GameObject("FinishPaletteUI", typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            _instance = go.AddComponent<FinishPaletteUI>();
            _instance.Build(canvas);
            PartColorPopover.Hide();   // same dock: one colour popover at a time
            _instance._panel.gameObject.SetActive(true);
            _instance.PositionPanel();
            return;
        }
        bool show = !_instance._panel.gameObject.activeSelf;
        if (show)
            PartColorPopover.Hide();
        _instance._panel.gameObject.SetActive(show);
        if (show)
            _instance.PositionPanel();
    }

    /// <summary>Close the popover; a no-op when it was never built.</summary>
    public static void Hide()
    {
        if (_instance != null && _instance._panel != null)
            _instance._panel.gameObject.SetActive(false);
    }

    public static bool IsOpen =>
        _instance != null && _instance._panel != null && _instance._panel.gameObject.activeSelf;

    void OnEnable()
    {
        FinishStyle.Changed += RefreshSelection;
        UIThemeController.ThemeChanged += RefreshSelection;
    }

    void OnDisable()
    {
        FinishStyle.Changed -= RefreshSelection;
        UIThemeController.ThemeChanged -= RefreshSelection;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    // ------------------------------------------------------------------
    // Build
    // ------------------------------------------------------------------

    void Build(Canvas canvas)
    {
        _canvas = canvas;
        _theme = FindFirstObjectByType<UIThemeController>();
        StretchHost();

        Transform partsPanel = UIChrome.FindPanel(_canvas.transform, "PartsPanel");
        if (partsPanel != null)
        {
            var pImg = partsPanel.GetComponent<Image>();
            if (pImg != null && pImg.sprite != null)
            {
                _cardSprite = pImg.sprite;
                _cardPpu = pImg.pixelsPerUnitMultiplier;
            }
            var text = partsPanel.GetComponentInChildren<TMP_Text>(true);
            if (text != null && text.font != null)
                _font = text.font;
        }

        var go = new GameObject("PalettePanel", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(transform, false);
        _panel = (RectTransform)go.transform;
        _panel.sizeDelta = new Vector2(PanelWidth, PanelHeight);
        PositionPanel();

        var img = go.GetComponent<Image>();
        img.color = CardColor;
        StyleCard(img, 1.2f);
        if (_theme != null)
            _theme.cardImages.Add(img);

        UiPolish.SoftShadow(_panel);

        TextMeshProUGUI title = CreateText(_panel, "Title", "Colour palette", 18f, Ink, true);
        PlaceTop(title.rectTransform, 20f, -20f, 220f, 24f);
        RegisterInk(title);

        BuildCloseButton();

        TextMeshProUGUI hint = CreateText(_panel, "Hint",
            "Two swatches for every part that follows the palette · pick a part to colour it alone.",
            11.5f, Muted, false);
        PlaceTop(hint.rectTransform, 20f, -46f, PanelWidth - 40f, 30f);
        hint.textWrappingMode = TextWrappingModes.Normal;
        hint.overflowMode = TextOverflowModes.Ellipsis;
        RegisterMuted(hint);

        BuildSwatchRow("Panels", -78f, panels: true);
        _panelHex = CustomColorInputUI.Create(_panel, "PanelCustomRGB", _font,
            Margin, -138f, PanelWidth - 2f * Margin, FinishStyle.PanelSwatchCode, code => ApplyCustom(code, true));
        BuildSwatchRow("Veneers & caps", -188f, panels: false);
        _dressingHex = CustomColorInputUI.Create(_panel, "DressingCustomRGB", _font,
            Margin, -248f, PanelWidth - 2f * Margin, FinishStyle.DressingSwatchCode, code => ApplyCustom(code, false));

        _materialNote = CreateText(_panel, "MaterialNote", "", 11f, Muted, false);
        PlaceTop(_materialNote.rectTransform, 20f, -292f, PanelWidth - 40f, 58f);
        _materialNote.textWrappingMode = TextWrappingModes.Normal;
        RegisterMuted(_materialNote);

        BuildResetButton();

        RefreshSelection();
    }

    /// <summary>
    /// Two doors to the individual colours: the Colours panel (groups list,
    /// selection colouring) and a reset that drops every individually
    /// chosen part colour and colour group so the whole design follows the
    /// palette again (one undo step).
    /// </summary>
    void BuildResetButton()
    {
        float half = (PanelWidth - 2f * Margin - 8f) * 0.5f;
        Button groups = MakeBottomButton("Btn_ColourGroups", "Colour groups", Margin, half);
        groups.onClick.AddListener(PartColorPopover.Open);

        Button button = MakeBottomButton("Btn_ResetPartColours", "Reset part colours", Margin + half + 8f, half);
        button.onClick.AddListener(() =>
        {
            var build = FindFirstObjectByType<BuildController>();
            int cleared = PartColorTag.ClearAll(build != null ? build.ghostLayerMask.value : 0);
            bool hadGroups = PartColorGroups.Count > 0;
            PartColorGroups.Clear();
            if (cleared > 0 || hadGroups)
            {
                BuildHistory.NotifyChanged();
                SelectionStatus.Set(
                    $"Reset {cleared} part colour{(cleared == 1 ? "" : "s")} · everything follows the palette again. Ctrl+Z (Cmd+Z) to undo.", 5f);
            }
            else
            {
                SelectionStatus.Set("No individual part colours to reset.", 3f);
            }
        });
    }

    Button MakeBottomButton(string name, string text, float x, float width)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(_panel, false);
        var rt = (RectTransform)go.transform;
        PlaceTop(rt, x, -366f, width, 36f);

        var bg = go.GetComponent<Image>();
        bg.color = Surface;
        StyleCard(bg, 1.8f);
        if (_theme != null)
            _theme.surfaceImages.Add(bg);

        TextMeshProUGUI label = CreateText(rt, "Label", text, 12.5f, Ink, true);
        var labelRt = label.rectTransform;
        labelRt.anchorMin = Vector2.zero;
        labelRt.anchorMax = Vector2.one;
        labelRt.offsetMin = Vector2.zero;
        labelRt.offsetMax = Vector2.zero;
        label.alignment = TextAlignmentOptions.Midline;
        RegisterInk(label);

        var button = go.GetComponent<Button>();
        UiPolish.HoverTint(button);
        return button;
    }

    /// <summary>
    /// Dock the popover just above the band, left-aligned with the dock — the
    /// Palette card that opens it is in the dock below.
    ///
    /// It used to sit beside the LEFT PANEL, measuring that panel's offsets.
    /// The panel became a page inside the dock body, whose offsets are
    /// body-local zeros, so the measurement put the popover in the screen's
    /// bottom-left corner, on top of the dock. The band rides down when the
    /// dock collapses; the popover follows that offset at open time.
    /// Recomputed on every open.
    /// </summary>
    void PositionPanel()
    {
        var collapse = FindFirstObjectByType<DockCollapse>();
        float ride = collapse != null ? collapse.Offset : 0f;

        _panel.anchorMin = _panel.anchorMax = new Vector2(0f, 0f);
        _panel.pivot = new Vector2(0f, 0f);
        _panel.anchoredPosition = new Vector2(UIChrome.DockInset, UIChrome.AboveBandY + ride);
    }

    /// <summary>
    /// The host fills the canvas, so the panel's anchors are canvas anchors.
    /// Scenes and code paths that made the host without a RectTransform get
    /// one here rather than a panel positioned from the screen's centre.
    /// </summary>
    void StretchHost()
    {
        var host = transform as RectTransform;
        if (host == null)
            host = gameObject.AddComponent<RectTransform>();
        host.anchorMin = Vector2.zero;
        host.anchorMax = Vector2.one;
        host.offsetMin = Vector2.zero;
        host.offsetMax = Vector2.zero;
        host.localScale = Vector3.one;
    }

    void BuildCloseButton()
    {
        var go = new GameObject("Btn_Close", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(_panel, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-14f, -14f);
        rt.sizeDelta = new Vector2(28f, 28f);

        var bg = go.GetComponent<Image>();
        bg.color = Surface;
        StyleCard(bg, 1.4f);
        if (_theme != null)
            _theme.surfaceImages.Add(bg);

        // "×" not "✕": the dingbat is missing from the UI font.
        TextMeshProUGUI label = CreateText(rt, "Label", "×", 16f, Muted, false);
        var labelRt = label.rectTransform;
        labelRt.anchorMin = Vector2.zero;
        labelRt.anchorMax = Vector2.one;
        labelRt.offsetMin = Vector2.zero;
        labelRt.offsetMax = Vector2.zero;
        label.alignment = TextAlignmentOptions.Midline;
        RegisterMuted(label);

        var button = go.GetComponent<Button>();
        UiPolish.HoverTint(button);
        button.onClick.AddListener(Hide);
    }

    /// <summary>
    /// One row of swatches for a palette slot. A pick sets the open design's
    /// slot (and the preferred palette) and records one undo step — only
    /// when the slot really changed, so re-picking the current swatch
    /// leaves history alone.
    /// </summary>
    void BuildSwatchRow(string caption, float y, bool panels)
    {
        CreateSectionLabel(caption + "Label", caption.ToUpperInvariant(), y);

        // Slot = accent selection ring (behind) + the colour swatch on top.
        const float slotSize = 34f;
        const float swatchInset = 4f;
        float rowY = y - 20f;

        int count = 0;
        foreach (FinishStyle.Swatch s in FinishStyle.Swatches)
            if (panels || !s.PanelOnly)
                count++;

        // Justify the row: first swatch on the left margin, last on the right.
        float step = count > 1 ? (PanelWidth - 2f * Margin - slotSize) / (count - 1) : 0f;

        float x = Margin;
        foreach (FinishStyle.Swatch swatch in FinishStyle.Swatches)
        {
            if (!panels && swatch.PanelOnly)
                continue;

            var slotGo = new GameObject((panels ? "Panel_" : "Dress_") + swatch.Id,
                typeof(RectTransform), typeof(Button));
            slotGo.transform.SetParent(_panel, false);
            var slotRt = (RectTransform)slotGo.transform;
            PlaceTop(slotRt, x, rowY, slotSize, slotSize);
            x += step;

            var ringGo = new GameObject("Ring", typeof(RectTransform), typeof(Image));
            ringGo.transform.SetParent(slotRt, false);
            var ringRt = (RectTransform)ringGo.transform;
            ringRt.anchorMin = Vector2.zero;
            ringRt.anchorMax = Vector2.one;
            ringRt.offsetMin = Vector2.zero;
            ringRt.offsetMax = Vector2.zero;
            var ring = ringGo.GetComponent<Image>();
            ring.color = Accent;
            ring.raycastTarget = false;
            StyleCard(ring, 2.2f);
            ring.enabled = false;
            if (_theme != null)
                _theme.accentImages.Add(ring);
            (panels ? _panelRings : _dressingRings)[swatch.Id] = ring;

            var swatchGo = new GameObject("Swatch", typeof(RectTransform), typeof(Image));
            swatchGo.transform.SetParent(slotRt, false);
            var swatchRt = (RectTransform)swatchGo.transform;
            swatchRt.anchorMin = Vector2.zero;
            swatchRt.anchorMax = Vector2.one;
            swatchRt.offsetMin = new Vector2(swatchInset, swatchInset);
            swatchRt.offsetMax = new Vector2(-swatchInset, -swatchInset);
            var img = swatchGo.GetComponent<Image>();
            img.color = swatch.Color;
            StyleCard(img, 4f);
            var outline = swatchGo.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.10f);
            outline.effectDistance = new Vector2(1f, -1f);

            var button = slotGo.GetComponent<Button>();
            button.targetGraphic = img;
            UiPolish.HoverTint(button);

            string captured = swatch.Id;
            string capturedLabel = swatch.Label;
            button.onClick.AddListener(() =>
            {
                if (panels)
                {
                    bool changed = FinishStyle.PanelSwatchId != captured;
                    FinishStyle.SetPanelSwatch(captured);
                    if (changed)
                        BuildHistory.NotifyChanged();
                    SelectionStatus.Set($"Panels: {capturedLabel}.", 2.5f);
                }
                else
                {
                    bool changed = FinishStyle.DressingSwatchId != captured;
                    FinishStyle.SetDressingSwatch(captured);
                    if (changed)
                        BuildHistory.NotifyChanged();
                    SelectionStatus.Set($"Veneers & caps: {capturedLabel}.", 2.5f);
                }
            });
        }
    }

    void CreateSectionLabel(string name, string caption, float y)
    {
        TextMeshProUGUI label = CreateText(_panel, name, caption, 10.5f, Muted, true);
        PlaceTop(label.rectTransform, 20f, y, 220f, 14f);
        label.characterSpacing = 6f;
        RegisterMuted(label);
    }

    // ------------------------------------------------------------------
    // Selection highlight
    // ------------------------------------------------------------------

    /// <summary>
    /// The rings follow the open design's pair, whatever it is — a loaded
    /// design's palette highlights exactly as the user's own pick does.
    /// </summary>
    void RefreshSelection()
    {
        CustomColorInputUI.SetCurrent(_panelHex, FinishStyle.PanelSwatchCode);
        CustomColorInputUI.SetCurrent(_dressingHex, FinishStyle.DressingSwatchCode);
        HighlightRow(_panelRings, FinishStyle.PanelSwatchId);
        HighlightRow(_dressingRings, FinishStyle.DressingSwatchId);
        if (_materialNote != null)
            _materialNote.text = $"Panels: {FinishStyle.PanelSwatch.Label}" +
                (FinishStyle.PanelSwatch.Frosted ? " (translucent preview)" : " (opaque preview)") +
                $". Veneers & caps: {FinishStyle.DressingSwatch.Label}. Confirm physical samples and material specifications before ordering.";
    }

    void ApplyCustom(int code, bool panels)
    {
        int before = panels ? FinishStyle.PanelSwatchCode : FinishStyle.DressingSwatchCode;
        if (panels) FinishStyle.SetPanelSwatch(FinishStyle.IdOf(code));
        else FinishStyle.SetDressingSwatch(FinishStyle.IdOf(code));
        if (before != code) BuildHistory.NotifyChanged();
        SelectionStatus.Set($"{(panels ? "Panels" : "Veneers & caps")}: {FinishStyle.LabelOf(code)}.", 3f);
    }

    static void HighlightRow(System.Collections.Generic.Dictionary<string, Image> row, string selectedId)
    {
        foreach (var pair in row)
        {
            if (pair.Value == null)
                continue;
            pair.Value.enabled = pair.Key == selectedId;
        }
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    void RegisterInk(TextMeshProUGUI text)
    {
        if (_theme != null)
            _theme.inkTexts.Add(text);
    }

    void RegisterMuted(TextMeshProUGUI text)
    {
        if (_theme != null)
            _theme.mutedTexts.Add(text);
    }

    void StyleCard(Image img, float ppu)
    {
        if (_cardSprite == null)
            return;
        img.sprite = _cardSprite;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = _cardPpu * ppu;
    }

    TextMeshProUGUI CreateText(RectTransform parent, string name, string value,
        float size, Color color, bool bold)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var tmp = go.AddComponent<TextMeshProUGUI>();
        tmp.text = value;
        if (_font != null)
            tmp.font = _font;
        tmp.fontSize = size;
        tmp.color = color;
        tmp.alignment = TextAlignmentOptions.Left;
        tmp.textWrappingMode = TextWrappingModes.NoWrap;
        tmp.raycastTarget = false;
        if (bold)
            tmp.fontStyle = FontStyles.Bold;
        return tmp;
    }

    static void PlaceTop(RectTransform rt, float x, float y, float width, float height)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(width, height);
    }
}
