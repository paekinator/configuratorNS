using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The Colours panel: individual part colours and colour groups.
///
/// SELECTION — whatever is selected right now: the panels and frames the
/// marquee holds (a frame stands for every veneer and cap on it, unless
/// some of its own veneers are selected, in which case just those are) and
/// the veneers/caps picked by click, Shift+click or the drag rectangle. One
/// swatch row colours the selection. **Group selection** turns the
/// selection into a new colour group; the chips add it to an existing one.
///
/// GROUPS — every colour group of the design. A row selects the whole
/// group (its members highlight in the scene) so the swatch row then
/// recolours all of them at once: that is how whoever opens the design
/// later gives "group 1" another colour. The × dissolves a group; its
/// parts keep the colour they had.
///
/// The panel stays open until closed (×, a second Esc, arming a tool,
/// Space Mode); with nothing selected it still shows the groups. Built at
/// runtime in the house style, docked where the palette popover docks
/// (one of the two is open at a time). Every action is one undo step and
/// travels inside the design code.
/// </summary>
public class PartColorPopover : MonoBehaviour
{
    const float PanelWidth = 340f;
    const float Margin = 18f;
    const float SwatchSize = 34f;
    const float ChipWidth = 56f;
    const float ChipHeight = 30f;
    const float ChipGap = 6f;
    const float RowHeight = 30f;

    static PartColorPopover _instance;

    Canvas _canvas;
    Sprite _cardSprite;
    float _cardPpu = 1f;
    TMP_FontAsset _font;
    RectTransform _panel;
    Image _panelImage;
    RectTransform _content;
    ScrollRect _scroll;
    bool _dirty;

    // The group whose name is being edited: a design-mode group (code null)
    // or a group of one placed design's code. One at a time.
    string _renamingCode;
    int _renamingGroup;

    // Lite mode: the Space selection is followed by polling its version,
    // and the target is one colour group of one piece code.
    int _seenSpaceSelection;
    string _spaceTargetCode;
    int _spaceTargetGroup;
    readonly Dictionary<string, ConfigurationModel> _models = new Dictionary<string, ConfigurationModel>();

    static Color Ink => UIThemeController.InkColor;
    static Color Muted => UIThemeController.MutedColor;
    static Color Accent => UIThemeController.AccentColor;
    static Color Card => UIThemeController.CardColor;
    static Color Surface => UIThemeController.SurfaceColor;
    static Color Danger => UIThemeController.DangerColor;

    // ------------------------------------------------------------------
    // Entry
    // ------------------------------------------------------------------

    public static bool IsOpen =>
        _instance != null && _instance._panel != null && _instance._panel.gameObject.activeSelf;

    /// <summary>Show the panel for whatever is selected right now (or just the groups).</summary>
    public static void Open()
    {
        if (_instance == null)
        {
            var canvas = Object.FindFirstObjectByType<Canvas>();
            if (canvas == null)
                return;
            // A RectTransform host, stretched over the canvas in Build: the
            // panel's anchors are then canvas anchors. A plain Transform host
            // sat at the canvas centre, so "above the dock" was measured from
            // mid-screen and the top of the panel was cut off.
            var go = new GameObject("PartColorPopover", typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            _instance = go.AddComponent<PartColorPopover>();
            _instance.Build(canvas);
        }
        FinishPaletteUI.Hide();
        _instance._panel.gameObject.SetActive(true);
        _instance._panel.SetAsLastSibling();
        _instance.PositionPanel();
        _instance.Refresh();
    }

    public static void Hide()
    {
        if (_instance != null && _instance._panel != null)
            _instance._panel.gameObject.SetActive(false);
    }

    /// <summary>The selection or the colours changed: rebuild on the next frame if showing.</summary>
    public static void RefreshIfOpen()
    {
        if (IsOpen)
            _instance._dirty = true;
    }

    void OnEnable()
    {
        PartColorTag.Changed += MarkDirty;
        PartColorGroups.Changed += MarkDirty;
        PartColorSelection.Changed += MarkDirty;
        FinishStyle.Changed += MarkDirty;
        UIThemeController.ThemeChanged += MarkDirty;
    }

    void OnDisable()
    {
        PartColorTag.Changed -= MarkDirty;
        PartColorGroups.Changed -= MarkDirty;
        PartColorSelection.Changed -= MarkDirty;
        FinishStyle.Changed -= MarkDirty;
        UIThemeController.ThemeChanged -= MarkDirty;
    }

    void OnDestroy()
    {
        if (_instance == this)
            _instance = null;
    }

    void MarkDirty() => _dirty = true;

    void LateUpdate()
    {
        if (SpaceModeController.Active && _seenSpaceSelection != SpaceInstance.SelectionVersion)
        {
            _seenSpaceSelection = SpaceInstance.SelectionVersion;
            _dirty = true;
        }
        if (!_dirty)
            return;
        _dirty = false;
        if (IsOpen)
            Refresh();
    }

    // ------------------------------------------------------------------
    // Targets: what the colour applies to
    // ------------------------------------------------------------------

    sealed class Targets
    {
        public readonly List<GameObject> Panels = new List<GameObject>();
        public readonly List<Transform> Frames = new List<Transform>();
        public readonly List<FinishPartRef> Dressing = new List<FinishPartRef>();

        public int Count => Panels.Count + Frames.Count + Dressing.Count;
        public bool PanelsOnly => Panels.Count > 0 && Frames.Count == 0 && Dressing.Count == 0;

        public List<PartColor> Colors()
        {
            var list = new List<PartColor>(Count);
            foreach (GameObject p in Panels)
                list.Add(PartColorTag.PanelColorOf(p));
            foreach (Transform f in Frames)
            {
                PartColorTag tag = PartColorTag.Get(f);
                list.Add(tag != null ? tag.Lookup(DressingKey.WholeFrame) : default);
            }
            foreach (FinishPartRef d in Dressing)
                list.Add(d.Color);
            return list;
        }

        public string Summary()
        {
            var bits = new List<string>(3);
            if (Panels.Count > 0)
                bits.Add(Panels.Count == 1 ? "1 panel" : $"{Panels.Count} panels");
            if (Frames.Count > 0)
                bits.Add(Frames.Count == 1 ? "1 whole frame" : $"{Frames.Count} whole frames");
            if (Dressing.Count > 0)
                bits.Add(Dressing.Count == 1 ? Dressing[0].Model.ToLowerInvariant() : $"{Dressing.Count} veneers and caps");
            return string.Join(" · ", bits);
        }
    }

    static Targets Collect()
    {
        var targets = new Targets();
        var hostsWithDressing = new HashSet<Transform>();
        if (PartColorSelection.Instance != null)
        {
            foreach (FinishPartRef part in PartColorSelection.Instance.Parts)
            {
                if (part == null || part.Host == null)
                    continue;
                targets.Dressing.Add(part);
                hostsWithDressing.Add(part.Host);
            }
        }

        MarqueeSelectionController marquee = MarqueeSelectionController.Instance;
        if (marquee != null)
        {
            foreach (SelectableBeam sel in marquee.Selected)
            {
                if (sel == null)
                    continue;
                var pi = sel.GetComponentInParent<PanelInstance>();
                if (pi != null)
                {
                    targets.Panels.Add(pi.gameObject);
                    continue;
                }
                Transform root = MarqueeSelectionController.PartRootOf(sel);
                if (root == null || StructureClipboard.CleanPartId(root.name) == null || targets.Frames.Contains(root))
                    continue;
                // A frame some of whose own veneers are selected (a rectangle
                // over part of a post) is represented by those veneers, not
                // by the whole frame.
                if (hostsWithDressing.Contains(root))
                    continue;
                targets.Frames.Add(root);
            }
        }
        return targets;
    }

    /// <summary>The one group every target is in (and which exists); 0 otherwise.</summary>
    static int CommonGroup(List<PartColor> colors)
    {
        if (colors.Count == 0)
            return 0;
        int group = colors[0].Group;
        if (group <= 0)
            return 0;
        foreach (PartColor c in colors)
            if (c.Group != group)
                return 0;
        return PartColorGroups.Exists(group) ? group : 0;
    }

    /// <summary>The swatch every target resolves to; -1 when they differ.</summary>
    static int CommonSwatch(List<PartColor> colors)
    {
        if (colors.Count == 0)
            return -1;
        int swatch = PartColorGroups.Resolve(colors[0]);
        foreach (PartColor c in colors)
            if (PartColorGroups.Resolve(c) != swatch)
                return -1;
        return swatch;
    }

    static bool AnyGrouped(List<PartColor> colors)
    {
        foreach (PartColor c in colors)
            if (c.Group > 0)
                return true;
        return false;
    }

    static bool AllDefault(List<PartColor> colors)
    {
        foreach (PartColor c in colors)
            if (!c.IsDefault)
                return false;
        return true;
    }

    // ------------------------------------------------------------------
    // Actions
    // ------------------------------------------------------------------

    void ApplySwatch(Targets targets, int code)
    {
        List<PartColor> colors = targets.Colors();
        int group = CommonGroup(colors);
        if (group > 0)
        {
            PartColorGroups.Set(group, code);
            SelectionStatus.Set($"Colour group {group} is now {FinishStyle.LabelOf(code)} · every part in the group changed.", 4f);
        }
        else
        {
            SetAll(targets, PartColor.Of(code));
            SelectionStatus.Set($"{Capitalise(targets.Summary())}: {FinishStyle.LabelOf(code)}.", 3f);
        }
        Commit();
    }

    /// <summary>The selection becomes a new colour group, wearing the colour it has now.</summary>
    void GroupSelection(Targets targets)
    {
        int seed = CommonSwatch(targets.Colors());
        if (seed <= 0)
            seed = targets.PanelsOnly
                ? FinishStyle.CodeOf(FinishStyle.PanelSwatchId)
                : FinishStyle.CodeOf(FinishStyle.DressingSwatchId);
        int group = PartColorGroups.Create(seed);
        SetAll(targets, PartColor.InGroup(group));
        SelectionStatus.Set($"{PartColorGroups.NameOf(group)} created with {targets.Count} part{(targets.Count == 1 ? "" : "s")} ({FinishStyle.LabelOf(seed)}) · pick a swatch to recolour the whole group, or Rename it.", 5f);
        Commit();
    }

    void AddToGroup(Targets targets, int group)
    {
        SetAll(targets, PartColor.InGroup(group));
        SelectionStatus.Set($"{Capitalise(targets.Summary())} added to {PartColorGroups.NameOf(group)} ({FinishStyle.LabelOf(PartColorGroups.SwatchOf(group))}).", 4f);
        Commit();
    }

    /// <summary>Name a design-mode group; an empty name goes back to "Group N". One undo step.</summary>
    void RenameDesignGroup(int group, string name)
    {
        if (!PartColorGroups.Rename(group, name))
            return;
        SelectionStatus.Set($"Colour group renamed to \"{PartColorGroups.NameOf(group)}\".", 3f);
        BuildHistory.NotifyChanged();
        _dirty = true;
    }

    /// <summary>Leave the group but keep the colour the parts had in it.</summary>
    void Ungroup(Targets targets)
    {
        foreach (GameObject p in targets.Panels)
        {
            PartColor c = PartColorTag.PanelColorOf(p);
            if (c.Group > 0)
                PartColorTag.SetPanelColor(p, PartColor.Of(PartColorGroups.Resolve(c)), notify: false);
        }
        foreach (Transform f in targets.Frames)
            UngroupEntries(PartColorTag.Get(f), 0);
        foreach (FinishPartRef d in targets.Dressing)
        {
            PartColor c = d.Color;
            if (c.Group > 0)
                PartColorTag.SetDressingColor(d.Host, d.Key, PartColor.Of(PartColorGroups.Resolve(c)), notify: false);
        }
        SelectionStatus.Set($"{Capitalise(targets.Summary())} removed from their colour group · they keep the colour.", 4f);
        Commit();
    }

    /// <summary>Remove a group; every member keeps the colour it wore as explicit colour.</summary>
    void DissolveGroup(int group)
    {
        var panels = new List<GameObject>();
        var frames = new List<Transform>();
        var parts = new List<(Transform Host, DressingKey Key)>();
        PartColorTag.GroupMembers(group, panels, frames, parts);
        int swatch = PartColorGroups.SwatchOf(group);
        foreach (GameObject p in panels)
            PartColorTag.SetPanelColor(p, PartColor.Of(swatch), notify: false);
        var hosts = new HashSet<Transform>(frames);
        foreach ((Transform host, DressingKey _) in parts)
            hosts.Add(host);
        foreach (Transform host in hosts)
            UngroupEntries(PartColorTag.Get(host), group);
        string name = PartColorGroups.NameOf(group);
        PartColorGroups.Remove(group);
        SelectionStatus.Set($"{name} dissolved · its {panels.Count + frames.Count + parts.Count} parts keep {FinishStyle.LabelOf(swatch)}.", 4f);
        Commit();
    }

    /// <summary>Turn a frame's grouped entries into explicit colours (all groups when <paramref name="group"/> is 0).</summary>
    static void UngroupEntries(PartColorTag tag, int group)
    {
        if (tag == null || tag.dressing == null)
            return;
        for (int i = 0; i < tag.dressing.Count; i++)
        {
            DressingColorEntry e = tag.dressing[i];
            if (e.Color.Group <= 0 || (group > 0 && e.Color.Group != group))
                continue;
            e.Color = PartColor.Of(PartColorGroups.Resolve(e.Color));
            tag.dressing[i] = e;
        }
    }

    void ResetToPalette(Targets targets)
    {
        SetAll(targets, PartColor.Default);
        SelectionStatus.Set($"{Capitalise(targets.Summary())} follow the palette again.", 3f);
        Commit();
    }

    static void SetAll(Targets targets, PartColor color)
    {
        foreach (GameObject p in targets.Panels)
            PartColorTag.SetPanelColor(p, color, notify: false);
        foreach (Transform f in targets.Frames)
            PartColorTag.SetWholeFrameColor(f, color, notify: false);
        foreach (FinishPartRef d in targets.Dressing)
            PartColorTag.SetDressingColor(d.Host, d.Key, color, notify: false);
    }

    void Commit()
    {
        PartColorTag.NotifyChanged();
        BuildHistory.NotifyChanged();
        _dirty = true;
    }

    static string Capitalise(string text) =>
        string.IsNullOrEmpty(text) ? text : char.ToUpperInvariant(text[0]) + text.Substring(1);

    // ------------------------------------------------------------------
    // Build
    // ------------------------------------------------------------------

    void Build(Canvas canvas)
    {
        _canvas = canvas;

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

        // The host fills the canvas so the panel's anchors are canvas anchors.
        var host = transform as RectTransform;
        if (host == null)
            host = gameObject.AddComponent<RectTransform>();
        Stretch(host);
        host.localScale = Vector3.one;

        var go = new GameObject("ColoursPanel", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(transform, false);
        _panel = (RectTransform)go.transform;
        _panel.sizeDelta = new Vector2(PanelWidth, 300f);
        _panelImage = go.GetComponent<Image>();
        _panelImage.color = Card;
        StyleCard(_panelImage, 1.2f);
        UiPolish.SoftShadow(_panel);

        // The content sits in a masked viewport and scrolls when it is taller
        // than the room above the band. A design with many groups, or several
        // selected designs each with groups, used to grow the panel past the
        // top of the screen, where the swatch row lived — so the colour of a
        // group could not be changed at all.
        var viewportGo = new GameObject("Viewport", typeof(RectTransform), typeof(RectMask2D));
        viewportGo.transform.SetParent(_panel, false);
        var viewport = (RectTransform)viewportGo.transform;
        Stretch(viewport);

        var contentGo = new GameObject("Content", typeof(RectTransform));
        contentGo.transform.SetParent(viewport, false);
        _content = (RectTransform)contentGo.transform;
        _content.anchorMin = new Vector2(0f, 1f);
        _content.anchorMax = new Vector2(1f, 1f);
        _content.pivot = new Vector2(0.5f, 1f);
        _content.anchoredPosition = Vector2.zero;
        _content.sizeDelta = new Vector2(0f, 300f);

        _scroll = go.AddComponent<ScrollRect>();
        _scroll.viewport = viewport;
        _scroll.content = _content;
        _scroll.horizontal = false;
        _scroll.vertical = true;
        _scroll.movementType = ScrollRect.MovementType.Clamped;
        _scroll.scrollSensitivity = 30f;

        PositionPanel();
    }

    /// <summary>
    /// Size the panel to its content, capped at the room between the band
    /// and the top of the screen; past the cap the content scrolls.
    /// </summary>
    void FitPanel(float contentHeight)
    {
        _content.sizeDelta = new Vector2(0f, contentHeight);
        _content.anchoredPosition = Vector2.zero;

        float canvasHeight = _canvas != null ? ((RectTransform)_canvas.transform).rect.height : 1080f;
        float available = Mathf.Max(200f, canvasHeight - _panel.anchoredPosition.y - 24f);
        float height = Mathf.Min(contentHeight, available);
        _panel.sizeDelta = new Vector2(PanelWidth, height);
        if (_scroll != null)
            _scroll.vertical = contentHeight > height + 0.5f;
    }

    /// <summary>
    /// Dock exactly where the palette popover docks (the two take turns in
    /// the same spot): just above the band, left-aligned with the dock — the
    /// same measurement <see cref="FinishPaletteUI"/> makes, so both popovers
    /// land in one place whatever the layout. See that method for why this
    /// no longer measures the retired left panel.
    /// </summary>
    void PositionPanel()
    {
        var collapse = FindFirstObjectByType<DockCollapse>();
        float ride = collapse != null ? collapse.Offset : 0f;

        _panel.anchorMin = _panel.anchorMax = new Vector2(0f, 0f);
        _panel.pivot = new Vector2(0f, 0f);
        _panel.anchoredPosition = new Vector2(UIChrome.DockInset, UIChrome.AboveBandY + ride);
    }

    // ------------------------------------------------------------------
    // Refresh: the whole content is rebuilt from the current state
    // ------------------------------------------------------------------

    void Refresh()
    {
        if (_panel == null)
            return;
        _panelImage.color = Card;

        for (int i = _content.childCount - 1; i >= 0; i--)
        {
            // Destroy is deferred: hide the old content now so the rebuilt
            // content never draws over it for a frame.
            GameObject old = _content.GetChild(i).gameObject;
            old.SetActive(false);
            Destroy(old);
        }

        if (SpaceModeController.Active)
        {
            RefreshSpace();
            return;
        }

        Targets targets = Collect();
        List<PartColor> colors = targets.Colors();
        int commonGroup = CommonGroup(colors);
        int commonSwatch = CommonSwatch(colors);

        float y = -20f;
        TextMeshProUGUI title = CreateText(_content, "Title", "Colours", 18f, Ink, true);
        PlaceTop(title.rectTransform, 20f, y, 220f, 24f);
        BuildCloseButton();
        y -= 30f;

        // ---- Selection ----
        CreateSectionLabel("SelectionLabel", "SELECTION", y);
        y -= 18f;
        if (targets.Count == 0)
        {
            TextMeshProUGUI empty = CreateText(_content, "Empty",
                "Nothing selected. Click a veneer, cap or panel · Shift+click or drag a rectangle to select several · Group selection makes them one colour group.",
                11.5f, Muted, false);
            empty.textWrappingMode = TextWrappingModes.Normal;
            PlaceTop(empty.rectTransform, 20f, y, PanelWidth - 40f, 46f);
            y -= 54f;
        }
        else
        {
            string mode = commonGroup > 0
                ? $"All in {PartColorGroups.NameOf(commonGroup)} · a swatch recolours the whole group."
                : AnyGrouped(colors)
                    ? "Mixed groups · a swatch gives just these parts their own colour."
                    : "A swatch colours just these parts.";
            TextMeshProUGUI summary = CreateText(_content, "Summary", Capitalise(targets.Summary()) + "\n" + mode, 11.5f, Muted, false);
            summary.textWrappingMode = TextWrappingModes.Normal;
            PlaceTop(summary.rectTransform, 20f, y, PanelWidth - 40f, 34f);
            y -= 40f;

            CreateSectionLabel("ColourLabel", commonGroup > 0 ? "COLOUR · " + PartColorGroups.NameOf(commonGroup).ToUpperInvariant() : "COLOUR", y);
            y -= 20f;
            BuildSwatchRow(y, commonSwatch, includePanelOnly: targets.PanelsOnly, code => ApplySwatch(targets, code));
            y -= SwatchSize + 6f;
            CustomColorInputUI.Create(_content, "SelectionCustomRGB", _font, Margin, y,
                PanelWidth - 2f * Margin, commonSwatch, code => ApplySwatch(targets, code));
            y -= 38f;
            TextMeshProUGUI current = CreateText(_content, "Current",
                commonSwatch < 0 ? "Mixed colours." : commonSwatch == 0 ? "Following the palette." : $"Currently {FinishStyle.LabelOf(commonSwatch)}.",
                11f, Muted, false);
            PlaceTop(current.rectTransform, 20f, y, PanelWidth - 40f, 14f);
            y -= 22f;

            y = BuildSelectionActions(targets, y, colors);

            if (PartColorGroups.Count > 0)
            {
                CreateSectionLabel("AddLabel", "ADD SELECTION TO GROUP", y);
                y -= 20f;
                y = BuildGroupChips(targets, y, commonGroup);
                y -= 4f;
            }
        }

        // ---- Groups ----
        y -= 6f;
        CreateSectionLabel("GroupsLabel", PartColorGroups.Count == 0 ? "COLOUR GROUPS · NONE YET" : "COLOUR GROUPS", y);
        y -= 18f;
        if (PartColorGroups.Count == 0)
        {
            TextMeshProUGUI none = CreateText(_content, "NoGroups",
                "Select several parts and press Group selection. Parts in a group always share one colour.",
                11.5f, Muted, false);
            none.textWrappingMode = TextWrappingModes.Normal;
            PlaceTop(none.rectTransform, 20f, y, PanelWidth - 40f, 32f);
            y -= 38f;
        }
        else
        {
            TextMeshProUGUI hint = CreateText(_content, "GroupsHint",
                "A row selects the whole group · pick its colour above · Rename says what it is.", 11f, Muted, false);
            PlaceTop(hint.rectTransform, 20f, y, PanelWidth - 40f, 14f);
            y -= 20f;
            foreach (KeyValuePair<int, int> g in PartColorGroups.All)
            {
                BuildGroupRow(g.Key, g.Value, y, commonGroup == g.Key);
                y -= RowHeight + 4f;
            }
        }

        y -= 4f;
        TextMeshProUGUI note = CreateText(_content, "Note",
            "Colours and groups are saved in the design code and are one undo step per action.",
            10.5f, Muted, false);
        note.textWrappingMode = TextWrappingModes.Normal;
        PlaceTop(note.rectTransform, 20f, y, PanelWidth - 40f, 28f);
        y -= 34f;

        FitPanel(-y + 4f);
    }

    void BuildCloseButton()
    {
        var go = new GameObject("Btn_Close", typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(_content, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 1f);
        rt.pivot = new Vector2(1f, 1f);
        rt.anchoredPosition = new Vector2(-14f, -14f);
        rt.sizeDelta = new Vector2(28f, 28f);

        var bg = go.GetComponent<Image>();
        bg.color = Surface;
        StyleCard(bg, 1.4f);

        // "×" not "✕": the dingbat is missing from the UI font.
        TextMeshProUGUI label = CreateText(rt, "Label", "×", 16f, Muted, false);
        Stretch(label.rectTransform);
        label.alignment = TextAlignmentOptions.Midline;

        var button = go.GetComponent<Button>();
        UiPolish.HoverTint(button);
        button.onClick.AddListener(Hide);
    }

    void BuildSwatchRow(float y, int selectedCode, bool includePanelOnly, System.Action<int> onPick)
    {
        var shown = new List<FinishStyle.Swatch>();
        foreach (FinishStyle.Swatch s in FinishStyle.Swatches)
            if (includePanelOnly || !s.PanelOnly)
                shown.Add(s);

        float step = shown.Count > 1 ? (PanelWidth - 2f * Margin - SwatchSize) / (shown.Count - 1) : 0f;
        float x = Margin;
        foreach (FinishStyle.Swatch swatch in shown)
        {
            var slotGo = new GameObject("Swatch_" + swatch.Id, typeof(RectTransform), typeof(Button));
            slotGo.transform.SetParent(_content, false);
            var slotRt = (RectTransform)slotGo.transform;
            PlaceTop(slotRt, x, y, SwatchSize, SwatchSize);
            x += step;

            if (swatch.Code == selectedCode)
            {
                var ringGo = new GameObject("Ring", typeof(RectTransform), typeof(Image));
                ringGo.transform.SetParent(slotRt, false);
                Stretch((RectTransform)ringGo.transform);
                var ring = ringGo.GetComponent<Image>();
                ring.color = Accent;
                ring.raycastTarget = false;
                StyleCard(ring, 2.2f);
            }

            var swatchGo = new GameObject("Colour", typeof(RectTransform), typeof(Image));
            swatchGo.transform.SetParent(slotRt, false);
            var swatchRt = (RectTransform)swatchGo.transform;
            Stretch(swatchRt);
            swatchRt.offsetMin = new Vector2(4f, 4f);
            swatchRt.offsetMax = new Vector2(-4f, -4f);
            var img = swatchGo.GetComponent<Image>();
            img.color = swatch.Color;
            StyleCard(img, 4f);
            var outline = swatchGo.AddComponent<Outline>();
            outline.effectColor = new Color(0f, 0f, 0f, 0.10f);
            outline.effectDistance = new Vector2(1f, -1f);

            var button = slotGo.GetComponent<Button>();
            button.targetGraphic = img;
            UiPolish.HoverTint(button);
            int code = swatch.Code;
            button.onClick.AddListener(() => onPick(code));
        }
    }

    // ------------------------------------------------------------------
    // Space: the colour groups of placed designs
    // ------------------------------------------------------------------

    /// <summary>
    /// A placed design's structure and palette are sealed in Space, but its
    /// colour groups are the knobs its designer left: ONLY they can be
    /// recoloured here, never a single veneer and never the palette. Pick a
    /// group of a selected design, then a swatch, and every selected copy of
    /// that design is re-issued with the group recoloured (see
    /// SpaceInteractionController.RecolourGroup: one Space history step, the
    /// swatch written into the piece code). Groups can be renamed here too,
    /// since the name is what says which part of the design a customer is
    /// about to recolour. Nothing here reads or writes FinishStyle.
    /// </summary>
    void RefreshSpace()
    {
        var interaction = Object.FindFirstObjectByType<SpaceInteractionController>();
        var pieces = new List<(string code, string name, int copies)>();
        if (interaction != null)
        {
            foreach (SpaceInstance inst in interaction.Selected)
            {
                if (inst == null || string.IsNullOrEmpty(inst.code))
                    continue;
                int i = pieces.FindIndex(p => p.code == inst.code);
                if (i < 0)
                    pieces.Add((inst.code, inst.pieceName, 1));
                else
                    pieces[i] = (pieces[i].code, pieces[i].name, pieces[i].copies + 1);
            }
        }

        // The target must still be among the selected pieces.
        if (_spaceTargetCode != null && pieces.FindIndex(p => p.code == _spaceTargetCode) < 0)
        {
            _spaceTargetCode = null;
            _spaceTargetGroup = 0;
        }

        float y = -20f;
        TextMeshProUGUI title = CreateText(_content, "Title", "Colours", 18f, Ink, true);
        PlaceTop(title.rectTransform, 20f, y, 220f, 24f);
        BuildCloseButton();
        y -= 30f;

        // Nothing selected: nothing to offer. Space has no palette to edit
        // and colours no single part — only a selected design's preset
        // groups can change here, so the panel says just that.
        if (pieces.Count == 0)
        {
            TextMeshProUGUI empty = CreateText(_content, "Empty",
                "Select a placed design to see its colour groups · Space changes only the groups its designer preset.",
                11.5f, Muted, false);
            empty.textWrappingMode = TextWrappingModes.Normal;
            PlaceTop(empty.rectTransform, 20f, y, PanelWidth - 40f, 46f);
            y -= 54f;
            FitPanel(-y + 4f);
            return;
        }

        // ---- Colour of the picked group ----
        ConfigurationModel pickedModel = _spaceTargetGroup > 0 ? DecodeCached(_spaceTargetCode) : null;
        string pickedName = null;
        if (pickedModel != null)
        {
            int at = pickedModel.ColorGroups.FindIndex(g => g.Group == _spaceTargetGroup);
            if (at >= 0)
                pickedName = pickedModel.ColorGroups[at].DisplayName;
        }
        CreateSectionLabel("ColourLabel", pickedName != null ? "COLOUR · " + pickedName.ToUpperInvariant() : "COLOUR", y);
        y -= 20f;
        if (_spaceTargetGroup > 0)
        {
            int current = 0;
            bool panelsOnly = false;
            if (pickedModel != null)
            {
                current = pickedModel.ColorGroups.Find(g => g.Group == _spaceTargetGroup).Swatch;
                panelsOnly = SpaceGroupMembers(pickedModel, _spaceTargetGroup, out int dressingMembers) > 0 && dressingMembers == 0;
            }
            BuildSwatchRow(y, current, panelsOnly, ApplySpaceSwatch);
            y -= SwatchSize + 6f;
            CustomColorInputUI.Create(_content, "GroupCustomRGB", _font, Margin, y,
                PanelWidth - 2f * Margin, current, ApplySpaceSwatch);
            y -= 38f;
            string targetName = pieces.Find(p => p.code == _spaceTargetCode).name;
            TextMeshProUGUI applies = CreateText(_content, "Applies",
                $"Currently {FinishStyle.LabelOf(current)} · a swatch recolours {pickedName ?? "the group"} on every selected copy of {targetName}.",
                11f, Muted, false);
            applies.textWrappingMode = TextWrappingModes.Normal;
            PlaceTop(applies.rectTransform, 20f, y, PanelWidth - 40f, 30f);
            y -= 36f;
        }
        else
        {
            TextMeshProUGUI pick = CreateText(_content, "Pick", "Pick a group below, then a swatch.", 11.5f, Muted, false);
            PlaceTop(pick.rectTransform, 20f, y, PanelWidth - 40f, 16f);
            y -= 24f;
        }

        // ---- Selected designs and their groups ----
        CreateSectionLabel("PiecesLabel", "SELECTED DESIGNS", y);
        y -= 18f;
        foreach ((string code, string name, int copies) in pieces)
        {
            TextMeshProUGUI header = CreateText(_content, "Piece", copies > 1 ? $"{name} × {copies}" : name, 12.5f, Ink, true);
            header.overflowMode = TextOverflowModes.Ellipsis;
            PlaceTop(header.rectTransform, 20f, y, PanelWidth - 40f, 18f);
            y -= 22f;

            ConfigurationModel model = DecodeCached(code);
            if (model == null || model.ColorGroups.Count == 0)
            {
                TextMeshProUGUI none = CreateText(_content, "NoGroups",
                    $"No colour groups in this design · its designer makes them in {UIChrome.DesignLabel} (Customise).", 11f, Muted, false);
                PlaceTop(none.rectTransform, 20f, y, PanelWidth - 40f, 14f);
                y -= 22f;
                continue;
            }
            foreach (ColorGroupRecord g in model.ColorGroups)
            {
                int members = SpaceGroupMembers(model, g.Group, out _);
                BuildSpaceGroupRow(code, g.Group, g.DisplayName, g.Swatch, members, y,
                    active: code == _spaceTargetCode && g.Group == _spaceTargetGroup);
                y -= RowHeight + 4f;
            }
            y -= 4f;
        }

        TextMeshProUGUI note = CreateText(_content, "Note",
            "Colours and group names are part of a design's code: a change re-issues the selected copies with the new code (one undo step). Other copies keep theirs.",
            10.5f, Muted, false);
        note.textWrappingMode = TextWrappingModes.Normal;
        PlaceTop(note.rectTransform, 20f, y, PanelWidth - 40f, 42f);
        y -= 48f;

        FitPanel(-y + 4f);
    }

    void BuildSpaceGroupRow(string code, int group, string displayName, int swatch, int members, float y, bool active)
    {
        var rowGo = new GameObject("Group_" + group, typeof(RectTransform), typeof(Image), typeof(Button));
        rowGo.transform.SetParent(_content, false);
        var rt = (RectTransform)rowGo.transform;
        PlaceTop(rt, Margin, y, PanelWidth - 2f * Margin, RowHeight);

        var bg = rowGo.GetComponent<Image>();
        bg.color = active ? new Color(Accent.r, Accent.g, Accent.b, 0.22f) : Surface;
        StyleCard(bg, 1.8f);

        AddDot(rt, swatch, new Vector2(9f, 0f), 14f);

        // One line: the name, then what it wears and how much of the design
        // it covers. Names can be long, so the line ellipsizes before the
        // chips rather than running under them.
        TextMeshProUGUI name = CreateText(rt, "Name",
            $"{displayName}  ·  {FinishStyle.LabelOf(swatch)} · {members} part{(members == 1 ? "" : "s")}", 12f, Ink, true);
        var nameRt = name.rectTransform;
        Stretch(nameRt);
        nameRt.offsetMin = new Vector2(30f, 0f);
        nameRt.offsetMax = new Vector2(-128f, 0f);
        name.alignment = TextAlignmentOptions.MidlineLeft;
        name.overflowMode = TextOverflowModes.Ellipsis;

        string capturedCode = code;
        int capturedGroup = group;

        if (_renamingCode == code && _renamingGroup == group)
        {
            name.gameObject.SetActive(false);
            BuildRenameField(rt, displayName, value => RenameSpaceGroup(capturedCode, capturedGroup, value));
        }
        else
        {
            AddChip(rt, "Btn_Rename", "Rename", -64f, 58f, Card, Ink, () =>
            {
                _renamingCode = capturedCode;
                _renamingGroup = capturedGroup;
                _dirty = true;
            });
        }

        var chipGo = new GameObject("Btn_Pick", typeof(RectTransform), typeof(Image));
        chipGo.transform.SetParent(rt, false);
        var chipRt = (RectTransform)chipGo.transform;
        chipRt.anchorMin = chipRt.anchorMax = new Vector2(1f, 0.5f);
        chipRt.pivot = new Vector2(1f, 0.5f);
        chipRt.anchoredPosition = new Vector2(-4f, 0f);
        chipRt.sizeDelta = new Vector2(56f, 22f);
        var chipBg = chipGo.GetComponent<Image>();
        chipBg.color = active ? Accent : Card;
        chipBg.raycastTarget = false;
        StyleCard(chipBg, 2.2f);
        TextMeshProUGUI chipText = CreateText(chipRt, "Label", active ? "Picked" : "Pick", 11f, active ? Color.white : Ink, true);
        Stretch(chipText.rectTransform);
        chipText.alignment = TextAlignmentOptions.Midline;

        var button = rowGo.GetComponent<Button>();
        UiPolish.HoverTint(button);
        string pickedName = displayName;
        button.onClick.AddListener(() =>
        {
            _spaceTargetCode = capturedCode;
            _spaceTargetGroup = capturedGroup;
            SelectionStatus.Set($"{pickedName} picked · choose a swatch to recolour it on the selected designs.", 4f);
            _dirty = true;
        });
    }

    void ApplySpaceSwatch(int swatchCode)
    {
        var interaction = Object.FindFirstObjectByType<SpaceInteractionController>();
        if (interaction == null || _spaceTargetGroup <= 0 || _spaceTargetCode == null)
            return;
        int group = _spaceTargetGroup;
        ConfigurationModel model = DecodeCached(_spaceTargetCode);
        int at = model != null ? model.ColorGroups.FindIndex(g => g.Group == group) : -1;
        string groupName = at >= 0 ? model.ColorGroups[at].DisplayName : "Group " + group;
        int pieces = interaction.RecolourGroup(_spaceTargetCode, group, swatchCode, out string recoloured);
        if (pieces == 0)
        {
            SelectionStatus.Set("Nothing to recolour · select the designs first and finish any move.", 3f);
            return;
        }
        // Follow the designs to their re-issued code so the row stays picked.
        _spaceTargetCode = recoloured;
        SelectionStatus.Set($"{groupName} is now {FinishStyle.LabelOf(swatchCode)} on {pieces} design{(pieces == 1 ? "" : "s")}.", 4f);
        _dirty = true;
    }

    /// <summary>Name a group of the selected placed designs; the re-issued code carries the name.</summary>
    void RenameSpaceGroup(string code, int group, string name)
    {
        var interaction = Object.FindFirstObjectByType<SpaceInteractionController>();
        if (interaction == null)
            return;
        int pieces = interaction.RenameGroup(code, group, name, out string renamed);
        if (pieces == 0)
            return;
        if (_spaceTargetCode == code)
            _spaceTargetCode = renamed;
        SelectionStatus.Set($"Colour group renamed to \"{(string.IsNullOrWhiteSpace(name) ? "Group " + group : name.Trim())}\" on {pieces} design{(pieces == 1 ? "" : "s")}.", 3f);
        _dirty = true;
    }

    ConfigurationModel DecodeCached(string code)
    {
        if (string.IsNullOrEmpty(code))
            return null;
        if (_models.TryGetValue(code, out ConfigurationModel model))
            return model;
        try { model = ConfigurationCodec.Decode(code); }
        catch (ConfigurationCodeException) { model = null; }
        if (_models.Count > 64)
            _models.Clear();
        _models[code] = model;
        return model;
    }

    /// <summary>Members of a group in a piece's design (panels + coloured dressing entries).</summary>
    static int SpaceGroupMembers(ConfigurationModel model, int group, out int dressingMembers)
    {
        int panels = 0;
        dressingMembers = 0;
        foreach (PanelRecord p in model.Panels)
            if (p.Color.Group == group)
                panels++;
        foreach (BeamRecord b in model.Beams)
        {
            if (b.Dressing == null)
                continue;
            foreach (DressingColorEntry e in b.Dressing)
                if (e.Color.Group == group)
                    dressingMembers++;
        }
        return panels + dressingMembers;
    }

    float BuildSelectionActions(Targets targets, float y, List<PartColor> colors)
    {
        var actions = new List<(string label, bool primary, UnityEngine.Events.UnityAction action)>
        {
            ("Group selection", true, () => GroupSelection(targets))
        };
        if (AnyGrouped(colors))
            actions.Add(("Ungroup", false, () => Ungroup(targets)));
        if (targets.Dressing.Count > 0 && PartColorSelection.Instance != null)
            actions.Add(("Whole frame", false, () => PartColorSelection.Instance.ExpandToHosts()));
        if (!AllDefault(colors))
            actions.Add(("Follow palette", false, () => ResetToPalette(targets)));

        // Two per row: the primary action wide on the left when alone.
        int perRow = 2;
        float width = (PanelWidth - 2f * Margin - ChipGap) / perRow;
        for (int i = 0; i < actions.Count; i++)
        {
            (string label, bool primary, UnityEngine.Events.UnityAction action) = actions[i];
            float x = Margin + (i % perRow) * (width + ChipGap);
            float rowY = y - (i / perRow) * (32f + ChipGap);
            float w = actions.Count == 1 ? PanelWidth - 2f * Margin : width;
            BuildButton("Btn_" + label.Replace(" ", ""), label, x, rowY, w, 32f,
                primary ? Accent : Surface, primary ? Color.white : Ink, action);
        }
        int rows = (actions.Count + perRow - 1) / perRow;
        return y - rows * (32f + ChipGap) - 6f;
    }

    float BuildGroupChips(Targets targets, float y, int commonGroup)
    {
        var chips = new List<(int group, int swatch)>();
        foreach (KeyValuePair<int, int> g in PartColorGroups.All)
            chips.Add((g.Key, g.Value));

        int perRow = Mathf.Max(1, Mathf.FloorToInt((PanelWidth - 2f * Margin + ChipGap) / (ChipWidth + ChipGap)));
        for (int i = 0; i < chips.Count; i++)
        {
            (int group, int swatch) = chips[i];
            float x = Margin + (i % perRow) * (ChipWidth + ChipGap);
            float rowY = y - (i / perRow) * (ChipHeight + ChipGap);
            bool active = commonGroup == group;

            var chipGo = new GameObject("Chip_G" + group, typeof(RectTransform), typeof(Image), typeof(Button));
            chipGo.transform.SetParent(_content, false);
            var rt = (RectTransform)chipGo.transform;
            PlaceTop(rt, x, rowY, ChipWidth, ChipHeight);

            var bg = chipGo.GetComponent<Image>();
            bg.color = active ? new Color(Accent.r, Accent.g, Accent.b, 0.22f) : Surface;
            StyleCard(bg, 1.8f);

            AddDot(rt, swatch, new Vector2(7f, 0f), 12f);

            TextMeshProUGUI text = CreateText(rt, "Label", "G" + group, 12f, Ink, true);
            var textRt = text.rectTransform;
            Stretch(textRt);
            textRt.offsetMin = new Vector2(23f, 0f);
            textRt.offsetMax = new Vector2(-4f, 0f);
            text.alignment = TextAlignmentOptions.MidlineLeft;

            var button = chipGo.GetComponent<Button>();
            UiPolish.HoverTint(button);
            int captured = group;
            button.onClick.AddListener(() => AddToGroup(targets, captured));
        }

        int rows = (chips.Count + perRow - 1) / perRow;
        return y - rows * (ChipHeight + ChipGap);
    }

    void BuildGroupRow(int group, int swatch, float y, bool active)
    {
        var rowGo = new GameObject("Group_" + group, typeof(RectTransform), typeof(Image), typeof(Button));
        rowGo.transform.SetParent(_content, false);
        var rt = (RectTransform)rowGo.transform;
        PlaceTop(rt, Margin, y, PanelWidth - 2f * Margin, RowHeight);

        var bg = rowGo.GetComponent<Image>();
        bg.color = active ? new Color(Accent.r, Accent.g, Accent.b, 0.22f) : Surface;
        StyleCard(bg, 1.8f);

        AddDot(rt, swatch, new Vector2(9f, 0f), 14f);

        int members = PartColorTag.CountGroupMembers(group);
        int captured = group;

        // One line: the name, then what it wears and how much it covers.
        TextMeshProUGUI name = CreateText(rt, "Name",
            $"{PartColorGroups.NameOf(group)}  ·  {FinishStyle.LabelOf(swatch)} · {members} part{(members == 1 ? "" : "s")}",
            12f, Ink, true);
        var nameRt = name.rectTransform;
        Stretch(nameRt);
        nameRt.offsetMin = new Vector2(30f, 0f);
        nameRt.offsetMax = new Vector2(-156f, 0f);
        name.alignment = TextAlignmentOptions.MidlineLeft;
        name.overflowMode = TextOverflowModes.Ellipsis;

        if (_renamingCode == null && _renamingGroup == group)
        {
            name.gameObject.SetActive(false);
            BuildRenameField(rt, PartColorGroups.NameOf(group), value => RenameDesignGroup(captured, value));
        }
        else
        {
            // Rename, left of Select. A name is what tells whoever opens the
            // design later which part of it "Doors" or "Shelf backs" is.
            AddChip(rt, "Btn_Rename", "Rename", -92f, 58f, Card, Ink, () =>
            {
                _renamingCode = null;
                _renamingGroup = captured;
                _dirty = true;
            });
        }

        var select = rowGo.GetComponent<Button>();
        UiPolish.HoverTint(select);
        select.onClick.AddListener(() =>
        {
            PartColorSelection.SelectGroup(captured);
            _dirty = true;
        });

        // Select chip (the row itself selects too; the chip says so).
        AddChip(rt, "Btn_Select", "Select", -32f, 56f, Accent, Color.white, () =>
        {
            PartColorSelection.SelectGroup(captured);
            _dirty = true;
        });

        // Dissolve.
        var xGo = new GameObject("Btn_Dissolve", typeof(RectTransform), typeof(Image), typeof(Button));
        xGo.transform.SetParent(rt, false);
        var xRt = (RectTransform)xGo.transform;
        xRt.anchorMin = xRt.anchorMax = new Vector2(1f, 0.5f);
        xRt.pivot = new Vector2(1f, 0.5f);
        xRt.anchoredPosition = new Vector2(-4f, 0f);
        xRt.sizeDelta = new Vector2(24f, 22f);
        var xBg = xGo.GetComponent<Image>();
        xBg.color = Card;
        StyleCard(xBg, 2.2f);
        TextMeshProUGUI xText = CreateText(xRt, "Label", "×", 14f, Danger, false);
        Stretch(xText.rectTransform);
        xText.alignment = TextAlignmentOptions.Midline;
        var xButton = xGo.GetComponent<Button>();
        UiPolish.HoverTint(xButton);
        xButton.onClick.AddListener(() => DissolveGroup(captured));
    }

    // ------------------------------------------------------------------
    // Helpers
    // ------------------------------------------------------------------

    /// <summary>A small right-anchored chip button inside a row.</summary>
    void AddChip(RectTransform row, string name, string label, float right, float width,
        Color bg, Color fg, UnityEngine.Events.UnityAction onClick)
    {
        var chipGo = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        chipGo.transform.SetParent(row, false);
        var chipRt = (RectTransform)chipGo.transform;
        chipRt.anchorMin = chipRt.anchorMax = new Vector2(1f, 0.5f);
        chipRt.pivot = new Vector2(1f, 0.5f);
        chipRt.anchoredPosition = new Vector2(right, 0f);
        chipRt.sizeDelta = new Vector2(width, 22f);
        var chipBg = chipGo.GetComponent<Image>();
        chipBg.color = bg;
        StyleCard(chipBg, 2.2f);
        TextMeshProUGUI chipText = CreateText(chipRt, "Label", label, 11f, fg, true);
        Stretch(chipText.rectTransform);
        chipText.alignment = TextAlignmentOptions.Midline;
        var chipButton = chipGo.GetComponent<Button>();
        UiPolish.HoverTint(chipButton);
        chipButton.onClick.AddListener(onClick);
    }

    /// <summary>
    /// An inline name field over a group row. Enter keeps the new name (an
    /// empty one goes back to "Group N"), Esc cancels, clicking elsewhere
    /// keeps whatever was typed. Built here at runtime because the rows are.
    /// </summary>
    void BuildRenameField(RectTransform row, string current, System.Action<string> commit)
    {
        var go = new GameObject("NameEdit", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(row, false);
        var rt = (RectTransform)go.transform;
        Stretch(rt);
        rt.offsetMin = new Vector2(28f, 3f);
        rt.offsetMax = new Vector2(-66f, -3f);
        var bg = go.GetComponent<Image>();
        bg.color = Card;
        StyleCard(bg, 2.2f);

        var areaGo = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        areaGo.transform.SetParent(rt, false);
        var area = (RectTransform)areaGo.transform;
        Stretch(area);
        area.offsetMin = new Vector2(6f, 1f);
        area.offsetMax = new Vector2(-6f, -1f);

        TextMeshProUGUI text = CreateText(area, "Text", current, 12f, Ink, true);
        Stretch(text.rectTransform);
        text.alignment = TextAlignmentOptions.MidlineLeft;

        var input = go.AddComponent<TMP_InputField>();
        input.textViewport = area;
        input.textComponent = text;
        input.text = current;
        input.lineType = TMP_InputField.LineType.SingleLine;
        input.characterLimit = PartColorGroups.MaxNameLength;
        if (_font != null)
            input.fontAsset = _font;
        input.caretColor = Ink;
        input.customCaretColor = true;
        input.selectionColor = new Color(Accent.r, Accent.g, Accent.b, 0.35f);
        input.onEndEdit.AddListener(value =>
        {
            bool cancelled = input.wasCanceled;
            _renamingCode = null;
            _renamingGroup = 0;
            if (!cancelled)
                commit(value);
            _dirty = true;
        });

        // Focus the field so typing starts at once; the keyboard guards in
        // the scene controllers see a focused TMP_InputField and stand down.
        input.Select();
        input.ActivateInputField();
        input.MoveTextEnd(false);
    }

    void BuildButton(string name, string label, float x, float y, float width, float height,
        Color bg, Color fg, UnityEngine.Events.UnityAction action)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(_content, false);
        var rt = (RectTransform)go.transform;
        PlaceTop(rt, x, y, width, height);

        var img = go.GetComponent<Image>();
        img.color = bg;
        StyleCard(img, 1.8f);

        TextMeshProUGUI text = CreateText(rt, "Label", label, 12f, fg, true);
        Stretch(text.rectTransform);
        text.alignment = TextAlignmentOptions.Midline;

        var button = go.GetComponent<Button>();
        UiPolish.HoverTint(button);
        button.onClick.AddListener(action);
    }

    void AddDot(RectTransform parent, int swatchCode, Vector2 position, float size)
    {
        var dotGo = new GameObject("Dot", typeof(RectTransform), typeof(Image));
        dotGo.transform.SetParent(parent, false);
        var dotRt = (RectTransform)dotGo.transform;
        dotRt.anchorMin = dotRt.anchorMax = new Vector2(0f, 0.5f);
        dotRt.pivot = new Vector2(0f, 0.5f);
        dotRt.anchoredPosition = position;
        dotRt.sizeDelta = new Vector2(size, size);
        var dot = dotGo.GetComponent<Image>();
        dot.color = FinishStyle.TryFindByCode(swatchCode, out FinishStyle.Swatch s) ? s.Color : Color.white;
        dot.raycastTarget = false;
        StyleCard(dot, 6f);
        var outline = dotGo.AddComponent<Outline>();
        outline.effectColor = new Color(0f, 0f, 0f, 0.12f);
        outline.effectDistance = new Vector2(1f, -1f);
    }

    void CreateSectionLabel(string name, string caption, float y)
    {
        TextMeshProUGUI label = CreateText(_content, name, caption, 10.5f, Muted, true);
        PlaceTop(label.rectTransform, 20f, y, 280f, 14f);
        label.characterSpacing = 6f;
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

    static void Stretch(RectTransform rt)
    {
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = Vector2.zero;
        rt.offsetMax = Vector2.zero;
    }
}
