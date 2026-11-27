using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public class UIPartsPalette : MonoBehaviour
{
    [Header("Refs")]
    public BuildController buildController;
    public PanelGhostController panelGhost;

    [Header("UI")]
    public Transform gridParent;         // Content_Grid
    public Button partButtonPrefab;      // disabled template button

    [Header("Text Styling")]
    public TMP_FontAsset buttonFont;
    public float buttonFontSize = 24f;
    public bool overrideFontSize = false;

    [Header("Tool card typography")]
    [Tooltip("Uses the selected font set from the card template unless explicitly overridden above.")]
    [Min(8f)] public float cardTitleSize = 16f;
    [Min(8f)] public float cardCaptionSize = 11.5f;

    public Color normalTextColor = Color.white;
    public Color selectedTextColor = Color.black;

    [Header("Button Background Alpha")]
    public float selectedAlpha = 0.95f;
    public float unselectedAlpha = 0.60f;

    [Header("Button Background Colors (optional, overrides alpha)")]
    [Tooltip("When enabled, selection swaps the full background color instead of only alpha.")]
    public bool useBgColors = false;
    public Color selectedBgColor = Color.white;
    public Color normalBgColor = Color.white;

    [Header("Thumbnails (optional)")]
    [Tooltip("Sprites are loaded from Resources at this path + part id, e.g. PartThumbs/V5.")]
    public string thumbnailResourceFolder = "PartThumbs";

    [Header("Parts")]
    public List<string> verticalParts = new List<string>
    {
        "V1","V3","V5","V9","V13","V15","V17","V25"
    };

    public List<string> horizontalParts = new List<string>
    {
        "H1","H3","H5","H7","H11","H15","H19","H23"
    };

    // Twist tab list
    public List<string> twistParts = new List<string>
    {
        "T1","T3","T5","T7","T11","T15","T19","T23"
    };

    private readonly List<Button> _spawned = new List<Button>();

    void OnEnable()
    {
        UIInteractionState.OnModeChanged += HandleModeChanged;
        UIInteractionState.OnExperienceChanged += HandleExperienceChanged;
        UIThemeController.ThemeChanged += HighlightSelected;
    }

    void OnDisable()
    {
        UIInteractionState.OnModeChanged -= HandleModeChanged;
        UIInteractionState.OnExperienceChanged -= HandleExperienceChanged;
        UIThemeController.ThemeChanged -= HighlightSelected;
    }

    void HandleExperienceChanged(UIInteractionState.Experience experience)
    {
        if (experience == UIInteractionState.Experience.Expert)
            Rebuild();
        HighlightSelected();
    }

    void Start()
    {
        Rebuild();
        HighlightSelected();
    }

    void Update()
    {
        // Highlight can change when BuildController currentPartId changes
        HighlightSelected();

        // The canvas may not have had its size when Rebuild ran, and a window
        // resize changes how many cards fit at the design width.
        if (gridParent != null && gridParent.parent is RectTransform viewport &&
            !Mathf.Approximately(viewport.rect.width, _fittedViewportWidth))
            FitCardsToViewport();
    }

    void HandleModeChanged(UIInteractionState.Mode mode)
    {
        HighlightSelected();
    }

    FreePartSession _session;

    FreePartSession Session
    {
        get
        {
            if (_session == null)
                _session = FindFirstObjectByType<FreePartSession>();
            return _session;
        }
    }

    /// <summary>
    /// One button per part TYPE — nobody browsing the palette needs to know
    /// what a "V13" is. The size is chosen on a scale while placing.
    /// </summary>
    void Rebuild()
    {
        if (UIInteractionState.CurrentExperience == UIInteractionState.Experience.Guided)
            return;

        if (gridParent == null || partButtonPrefab == null)
            return;

        // Hard clear visible children
        for (int i = gridParent.childCount - 1; i >= 0; i--)
            Destroy(gridParent.GetChild(i).gameObject);

        _spawned.Clear();

        // Re-apply the gallery metrics, so scenes baked before the dock still
        // get the right shape. They come from UIChrome, NOT from literals:
        // this method overwrites whatever the builder baked, so a private copy
        // here silently wins.
        //
        // It used to force FixedColumnCount = 1 -- a single vertical column,
        // which was right for the old tall left panel and wrong for the short,
        // wide dock body. Six cards became 636 units tall in a 208-tall
        // viewport, childAlignment centred that column so it showed cards 3
        // and 4, and the ScrollRect scrolls only horizontally, so the other
        // four could not be reached. Vertical frame, Horizontal beam, Finish
        // and Palette were all still built and wired, and all invisible.
        if (gridParent.TryGetComponent(out GridLayoutGroup grid))
        {
            grid.constraint = GridLayoutGroup.Constraint.FixedRowCount;
            grid.constraintCount = UIChrome.PartCardRows;
            grid.cellSize = UIChrome.PartCardSize;
            grid.spacing = UIChrome.PartCardSpacing;
            grid.padding = new RectOffset(grid.padding.left, grid.padding.right, 0, 0);
        }

        AddCategoryButton(FreePartKind.Vertical, "Vertical frame",
            "Stands anywhere on the grid", "UI/FrameToolIcon");
        AddCategoryButton(FreePartKind.Horizontal, "Horizontal beam",
            "Starts at a blue ring on a frame", "UI/BeamToolIcon");
        AddCategoryButton(FreePartKind.Twist, "Twist beam",
            "A beam with rotated ends", "UI/TwistToolIcon");
        AddCategoryButton(FreePartKind.LoadBearing, "Load bearing bar",
            "Sits inside a bay · panels go over it", "UI/LoadBearingBarToolIcon");
        AddPanelButton();
        AddFinishButton();
        AddPaletteButton();

        FitCardsToViewport();
    }

    /// <summary>
    /// Narrowest a card may shrink to before it stops fitting its title.
    /// </summary>
    const float MinCardWidth = 160f;

    float _fittedViewportWidth = -1f;

    /// <summary>
    /// The gallery is ONE row, and six cards at the design width fill it
    /// exactly (see <see cref="UIChrome.PartCardSize"/>). The seventh card
    /// (Load bearing bar) would otherwise sit behind a horizontal scroll no
    /// one discovers — the very way four tools once vanished. Shrink the
    /// cells only as much as needed for every card to stay on screen; at the
    /// design width or wider nothing changes.
    /// </summary>
    void FitCardsToViewport()
    {
        if (gridParent == null || !gridParent.TryGetComponent(out GridLayoutGroup grid))
            return;
        var viewport = gridParent.parent as RectTransform;
        if (viewport == null)
            return;

        float viewportWidth = viewport.rect.width;
        if (viewportWidth <= 0f)
            return; // canvas not laid out yet — Update retries once it is

        _fittedViewportWidth = viewportWidth;
        int count = _spawned.Count;
        if (count == 0)
            return;

        float available = viewportWidth - grid.padding.horizontal - (count - 1) * grid.spacing.x;
        float width = Mathf.Clamp(available / count, MinCardWidth, UIChrome.PartCardSize.x);
        grid.cellSize = new Vector2(width, UIChrome.PartCardSize.y);
        FitTitles(width);
    }

    /// <summary>Where a card's title starts, and the margin it keeps on the right.</summary>
    const float TitleLeft = 52f;
    const float TitleRight = 8f;

    /// <summary>
    /// One title size for the whole row, small enough for the LONGEST title.
    ///
    /// With seven cards the cells shrink to about 180 units, and "Load
    /// bearing bar" at the design size is wider than the 116 that leaves
    /// beside the icon: it ran out of its card and under the next one, and
    /// "Horizontal beam" touched the edge. Shrinking only the long ones
    /// would give a row of mixed sizes, so every title takes the size the
    /// longest needs. At the design width nothing changes.
    /// </summary>
    void FitTitles(float cardWidth)
    {
        float room = cardWidth - TitleLeft - TitleRight;
        float size = cardTitleSize;

        foreach (Button card in _spawned)
        {
            TextMeshProUGUI title = card != null ? FindLabel(card.transform) : null;
            if (title == null || string.IsNullOrEmpty(title.text))
                continue;

            title.fontSize = cardTitleSize;
            float wanted = title.GetPreferredValues(title.text).x;
            if (wanted > room && wanted > 0f)
                size = Mathf.Min(size, cardTitleSize * room / wanted);
        }

        // Whole quarter points, and never so small the row stops reading as titles.
        size = Mathf.Max(12.5f, Mathf.Floor(size * 4f) / 4f);
        foreach (Button card in _spawned)
        {
            TextMeshProUGUI title = card != null ? FindLabel(card.transform) : null;
            if (title != null)
                title.fontSize = size;
        }
    }

    /// <summary>
    /// Opens the colour palette popover: a panel swatch and a veneer/cap
    /// swatch, the pair every part without its own colour wears. The pair is
    /// the open design's, saved in its code and undoable like any change.
    /// </summary>
    void AddPaletteButton()
    {
        // "Colours", not "Palette": one word for colour everywhere in the UI,
        // the same word the Space workspace's tab and the selection card use.
        Button btn = MakeCard("Btn_Palette", "Colours",
            "Panel and veneer swatches of this design", "UI/PaletteToolIcon");

        btn.onClick.AddListener(() =>
        {
            ActiveInteraction.Exit();
            FinishPaletteUI.Toggle();
            HighlightSelected();
        });

        _spawned.Add(btn);
    }

    /// <summary>
    /// "Finish" is the outer skin of the build (known internally as veneer) —
    /// one click dresses every frame in veneers and caps, and the dressing
    /// follows the build automatically until toggled off.
    /// </summary>
    void AddFinishButton()
    {
        Button btn = MakeCard("Btn_Finish", "Finish",
            "Dresses the frames in veneers and caps", "UI/FinishToolIcon");

        btn.onClick.AddListener(() =>
        {
            ActiveInteraction.Exit();
            FinishController.Ensure().Toggle();
            HighlightSelected();
        });

        _spawned.Add(btn);
    }

    /// <summary>The Panel tool lives in the same card list as the beam types.</summary>
    void AddPanelButton()
    {
        Button btn = MakeCard("Btn_Panel", "Panel",
            "Fills a bay between frames", "UI/PanelToolIcon");

        btn.onClick.AddListener(() =>
        {
            UIInteractionState.CurrentMode = UIInteractionState.Mode.Build;

            if (PanelGhost == null)
                return;

            bool armed = buildController != null &&
                         string.Equals(buildController.currentPartId, "PANEL",
                             System.StringComparison.OrdinalIgnoreCase);
            if (armed)
                PanelGhost.DisablePanelTool();
            else
            {
                ActiveInteraction.Exit();
                PanelGhost.EnablePanelTool();
            }

            HighlightSelected();
        });

        _spawned.Add(btn);
    }

    PanelGhostController PanelGhost
    {
        get
        {
            if (panelGhost == null)
                panelGhost = FindFirstObjectByType<PanelGhostController>();
            return panelGhost;
        }
    }

    void AddCategoryButton(FreePartKind kind, string title, string caption, string iconResource)
    {
        Button btn = MakeCard($"Btn_{kind}", title, caption, iconResource);

        FreePartKind captured = kind;
        btn.onClick.AddListener(() =>
        {
            UIInteractionState.CurrentMode = UIInteractionState.Mode.Build;

            if (Session != null)
            {
                // Clicking the armed tool again puts it away.
                bool putAway = Session.ActiveKind == captured;
                ActiveInteraction.Exit();
                if (!putAway)
                    Session.SetKind(captured);
            }

            HighlightSelected();
        });

        _spawned.Add(btn);
    }

    Button MakeCard(string name, string title, string caption, string iconResource)
    {
        var btn = Instantiate(partButtonPrefab, gridParent);
        btn.gameObject.SetActive(true);
        btn.name = name;

        // Restyle the baked size-card layout into a wide row:
        // small icon top-left, title beside it, caption wrapping below.
        var tmp = FindLabel(btn.transform);
        if (tmp != null)
        {
            tmp.text = title;
            if (buttonFont != null)
                tmp.font = buttonFont;
            tmp.fontSize = cardTitleSize;
            tmp.color = normalTextColor;
            tmp.alignment = TextAlignmentOptions.MidlineLeft;

            var rt = tmp.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(TitleLeft, -10f);
            rt.sizeDelta = new Vector2(-(TitleLeft + TitleRight), 28f);
            // If a title still does not fit (a very narrow window), end it
            // with an ellipsis inside its own card rather than under the next.
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.overflowMode = TextOverflowModes.Ellipsis;
        }

        Transform subChild = btn.transform.Find("Sub");
        if (subChild != null && subChild.TryGetComponent(out TextMeshProUGUI sub))
        {
            sub.text = caption;
            sub.fontSize = cardCaptionSize;
            sub.textWrappingMode = TextWrappingModes.Normal;
            sub.overflowMode = TextOverflowModes.Ellipsis;
            sub.alignment = TextAlignmentOptions.TopLeft;

            var rt = sub.rectTransform;
            rt.anchorMin = new Vector2(0f, 0f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(14f, 8f);
            rt.offsetMax = new Vector2(-12f, -44f);
        }

        Transform thumbChild = btn.transform.Find("Thumb");
        if (thumbChild != null && thumbChild.TryGetComponent(out Image thumb))
        {
            Sprite sprite = Resources.Load<Sprite>(iconResource);
            // Icons that were never baked as assets are drawn at runtime, so
            // every card carries a glyph.
            if (sprite == null && iconResource == "UI/PaletteToolIcon")
                sprite = UIIcons.Get("Palette");
            // The bar is a beam-family tool: if its own glyph is missing it
            // still reads as "a beam" rather than as a blank card.
            if (sprite == null && iconResource == "UI/LoadBearingBarToolIcon")
                sprite = Resources.Load<Sprite>("UI/BeamToolIcon");
            thumb.sprite = sprite;
            thumbChild.gameObject.SetActive(sprite != null);

            var rt = thumb.rectTransform;
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(14f, -11f);
            rt.sizeDelta = new Vector2(26f, 26f);
        }

        btn.onClick.RemoveAllListeners();
        return btn;
    }

    public void RefreshHighlights() => HighlightSelected();

    void HighlightSelected()
    {
        FreePartKind armed = Session != null ? Session.ActiveKind : FreePartKind.None;
        bool panelArmed = buildController != null &&
                          string.Equals(buildController.currentPartId, "PANEL",
                              System.StringComparison.OrdinalIgnoreCase);
        bool finishOn = FinishController.Instance != null && FinishController.Instance.IsOn;

        for (int i = 0; i < _spawned.Count; i++)
        {
            var b = _spawned[i];
            if (b == null) continue;

            bool active = (armed != FreePartKind.None && b.name == $"Btn_{armed}") ||
                          (panelArmed && b.name == "Btn_Panel") ||
                          (finishOn && b.name == "Btn_Finish") ||
                          (FinishPaletteUI.IsOpen && b.name == "Btn_Palette");

            var img = b.GetComponent<Image>();
            if (img != null)
            {
                if (useBgColors)
                {
                    img.color = active ? selectedBgColor : normalBgColor;
                }
                else
                {
                    var c = img.color;
                    c.a = active ? selectedAlpha : unselectedAlpha;
                    img.color = c;
                }
            }

            var tmp = FindLabel(b.transform);
            UIToolCardOutline.Apply(b.transform, active);
            if (tmp != null)
                tmp.color = active ? selectedTextColor : normalTextColor;

            Transform subChild = b.transform.Find("Sub");
            if (subChild != null && subChild.TryGetComponent(out TextMeshProUGUI sub))
            {
                Color c = active ? selectedTextColor : normalTextColor;
                c.a = 0.65f;
                sub.color = c;
            }

            Transform thumbChild = b.transform.Find("Thumb");
            if (thumbChild != null && thumbChild.TryGetComponent(out Image thumb))
                thumb.color = active ? selectedTextColor : normalTextColor;
        }
    }

    static TextMeshProUGUI FindLabel(Transform buttonRoot)
    {
        Transform label = buttonRoot.Find("Label");
        if (label != null && label.TryGetComponent(out TextMeshProUGUI tmp))
            return tmp;
        return buttonRoot.GetComponentInChildren<TextMeshProUGUI>(true);
    }

}
