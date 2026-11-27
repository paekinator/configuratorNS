using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Selection for placed parts (beams and panels) and decor, plus the floating
/// action card. One universal rule works in both the Tools and Parts tabs:
///   • click  = place / pick while a tool is armed (handled by the placement
///     tools); with NO tool armed, a click selects the part under the cursor
///     (a click on decor selects it through DecorController instead)
///   • drag   = draw a selection rectangle over the scene; it takes parts,
///     veneers and decor alike, starting on decor or not
/// Both roads end at a small card next to the selection with the available
/// actions: Copy (hand off to StructureClipboard), Delete, Deselect. Decor
/// caught by the rectangle is deleted with the parts but never copied: the
/// clipboard carries only the decor attached to the copied supports.
/// </summary>
public class MarqueeSelectionController : MonoBehaviour
{
    public Camera cam;
    public BuildController buildController;
    public PanelSlotManager panelSlotManager;
    public StructureClipboard clipboard;
    public BeamResizeSession resize;

    // Theme tokens, read live so the marquee and action card follow the
    // light/dark palette instead of carrying their own blue.
    static Color Accent => UIThemeController.AccentColor;
    static Color Ink => UIThemeController.InkColor;
    static Color Surface => UIThemeController.CardColor;
    static Color Danger => UIThemeController.DangerColor;

    readonly List<SelectableBeam> _selected = new List<SelectableBeam>();

    // Decor the rectangle selected. DecorController keeps its own single
    // click selection; the two never show at once (see ApplyRectSelection).
    readonly List<DecorInstance> _selectedDecor = new List<DecorInstance>();
    readonly List<LineRenderer> _decorOutlines = new List<LineRenderer>();
    Material _decorOutlineMaterial;

    public static MarqueeSelectionController Instance { get; private set; }

    void OnEnable()
    {
        Instance = this;
        UIThemeController.ThemeChanged += HandleThemeChanged;
    }

    void OnDisable()
    {
        UIThemeController.ThemeChanged -= HandleThemeChanged;
        HideDecorOutlines();
        if (Instance == this)
            Instance = null;
    }

    void OnDestroy()
    {
        if (_decorOutlineMaterial != null)
            Destroy(_decorOutlineMaterial);
    }

    void LateUpdate()
    {
        // Decor follows its supports in LateUpdate; outline after that.
        RefreshDecorOutlines();
    }

    void HandleThemeChanged()
    {
        if (_popup == null)
            return;
        Vector2 pos = _popup.anchoredPosition;
        bool show = _popup.gameObject.activeSelf;
        Destroy(_popup.gameObject);
        _popup = null;
        if (!show)
            return;
        BuildPopup();
        _popup.gameObject.SetActive(true);
        _popup.anchoredPosition = pos;
        _popup.SetAsLastSibling();
    }

    /// <summary>
    /// One intent at a time: arming any placement tool dismisses whatever was
    /// pending — the selection and its action card, a copied structure
    /// mid-stamp, and a running length adjustment.
    /// </summary>
    public static void CancelPending()
    {
        if (Instance != null)
        {
            Instance.ClearSelection();
            Instance.HidePopup();
        }
        PartColorSelection.ClearAll();
        PartColorPopover.Hide();
        if (StructureClipboard.Active != null && StructureClipboard.Active.IsActive)
            StructureClipboard.Active.Clear();
        if (BeamResizeSession.Instance != null && BeamResizeSession.Instance.IsActive)
            BeamResizeSession.Instance.Cancel();
    }

    bool _marqueeActive;
    Vector2 _startScreen;
    TemplateSession _session;
    FreePartSession _freeSession;

    Canvas _canvas;
    RectTransform _rect;
    RectTransform _popup;
    TextMeshProUGUI _popupLabel;
    Material _fallbackSelectionMaterial;
    TMP_FontAsset _font;
    Sprite _cardSprite;
    float _cardPpu = 1f;

    public IReadOnlyList<SelectableBeam> Selected => _selected;

    /// <summary>Decor items the rectangle selected (never decor picked by a click; that is DecorController.Selected).</summary>
    public IReadOnlyList<DecorInstance> SelectedDecor => _selectedDecor;

    /// <summary>True while anything a Delete or Esc would act on is selected.</summary>
    bool HasSelection => _selected.Count > 0 || _selectedDecor.Count > 0;

    /// <summary>The highlight material parts wear while selected (shared with the veneer selection).</summary>
    public Material SelectionMaterial => ResolveFallbackSelectionMaterial();

    void Update()
    {
        if (DecorController.OwnsInput)
        {
            _marqueeActive = false;
            HideRect();
            HidePopup();
            return;
        }

        // While a copied structure is being stamped, the clipboard owns clicks.
        if (clipboard != null && clipboard.IsActive)
        {
            if (_marqueeActive)
            {
                _marqueeActive = false;
                HideRect();
            }
            if (HasSelection)
                ClearSelection();
            HidePopup();
            return;
        }

        // While a beam length scale is up, that session owns clicks (including
        // one frame past the commit so the click can't double as a pick).
        if (BeamResizeSession.Busy)
        {
            if (_marqueeActive)
            {
                _marqueeActive = false;
                HideRect();
            }
            HidePopup();
            return;
        }

        // Text fields own their keys: Backspace in a name or code box must
        // never delete the selection behind the dialog.
        bool typing = Typing();

        if (Input.GetKeyDown(KeyCode.Escape) && !typing)
        {
            // First Esc drops the selection, a second one closes the
            // Colours panel that may be showing the groups list.
            if (HasSelection || PartColorSelection.HasAny)
            {
                ClearSelection();
                HidePopup();
                PartColorSelection.ClearAll();
                PartColorPopover.RefreshIfOpen();
                SelectionStatus.Clear();
            }
            else if (PartColorPopover.IsOpen)
            {
                PartColorPopover.Hide();
            }
        }

        if ((Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) && HasSelection && !typing)
        {
            DeleteSelection();
            return;
        }

        // A clean click: with no placement tool armed it selects the part
        // under the cursor (Shift adds to / removes from the selection);
        // a click on empty space deselects everything, unless Shift is held.
        if (LeftClickGesture.ClickReleased && LeftClickGesture.PressClaim == null)
        {
            bool additive = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);

            if (!PlacementArmed && TryPickPart(out SelectableBeam picked, out FinishPartRef finishPart))
            {
                if (finishPart != null)
                {
                    // A veneer or cap: colour is its only action, so it goes
                    // straight into the colour selection and its popover.
                    if (!additive)
                    {
                        ClearSelection();
                        HidePopup();
                    }
                    if (PartColorSelection.Instance != null)
                        PartColorSelection.Instance.Click(finishPart, additive);
                    if (_selected.Count > 0 || PartColorSelection.HasAny)
                        PartColorPopover.Open();
                    else
                        PartColorPopover.RefreshIfOpen();
                }
                else
                {
                    if (!additive)
                        PartColorSelection.ClearAll();

                    if (additive)
                    {
                        // Shift+click toggles the part in the current selection.
                        if (_selected.Contains(picked))
                        {
                            picked.SetSelected(false);
                            _selected.Remove(picked);
                        }
                        else
                        {
                            picked.SetSelected(true);
                            _selected.Add(picked);
                        }
                    }
                    else
                    {
                        ClearSelection();
                        picked.SetSelected(true);
                        _selected.Add(picked);
                    }

                    if (_selected.Count > 0)
                    {
                        ShowPopup(Input.mousePosition);
                        SelectionStatus.Set(_selected.Count == 1
                            ? "1 part selected · Shift+click adds more · Esc deselects"
                            : $"{_selected.Count} parts selected · drag an arrow to move · Esc deselects");
                    }
                    else
                    {
                        HidePopup();
                        PartColorPopover.RefreshIfOpen();
                        SelectionStatus.Clear();
                    }
                }
            }
            else if (!additive &&
                     ((_popup != null && _popup.gameObject.activeSelf) || HasSelection ||
                      PartColorSelection.HasAny))
            {
                // Empty space clears the selection; the Colours panel stays
                // (its groups list is useful with nothing selected) until
                // its close button, Esc, or a tool dismisses it.
                ClearSelection();
                HidePopup();
                PartColorSelection.ClearAll();
                PartColorPopover.RefreshIfOpen();
                SelectionStatus.Clear();
            }
        }

        if (!_marqueeActive && LeftClickGesture.IsDragging &&
            LeftClickGesture.PressClaim == null && !LeftClickGesture.PressStartedOverUI)
        {
            LeftClickGesture.PressClaim = this;
            _marqueeActive = true;
            _startScreen = LeftClickGesture.PressPosition;
            HidePopup();
            // A rectangle replaces the selection; the veneer selection goes with it.
            PartColorSelection.ClearAll();
        }

        if (_marqueeActive)
            UpdateMarquee();
    }

    void UpdateMarquee()
    {
        Vector2 current = Input.mousePosition;
        DrawRect(_startScreen, current);
        ApplyRectSelection(_startScreen, current);

        int finishCount = PartColorSelection.Instance != null ? PartColorSelection.Instance.Count : 0;
        SelectionStatus.Set(HasSelection || finishCount > 0
            ? $"{Describe(_selected.Count, finishCount, _selectedDecor.Count)} in selection · release to choose an action"
            : "Drag over parts, veneers, panels and decor to select them");

        if (!Input.GetMouseButton(0))
        {
            _marqueeActive = false;
            HideRect();
            FinishRect(current);
        }
    }

    /// <summary>The release end of a rectangle: card, status and the Colours panel for any finishes.</summary>
    void FinishRect(Vector2 current)
    {
        int finishCount = PartColorSelection.Instance != null ? PartColorSelection.Instance.Count : 0;
        string described = Describe(_selected.Count, finishCount, _selectedDecor.Count);

        if (HasSelection)
        {
            ShowPopup(current);
            SelectionStatus.Set($"{described} selected · Esc deselects");
        }
        else
        {
            SelectionStatus.Clear();
        }

        // Finishes caught by the rectangle go straight to the Colours
        // panel: colouring or grouping is the only thing to do with them.
        if (finishCount > 0)
        {
            PartColorPopover.Open();
            SelectionStatus.Set($"{described} selected · Group selection makes them one colour group · Esc deselects");
        }
        else
        {
            PartColorPopover.RefreshIfOpen();
        }
    }

    /// <summary>
    /// Select everything inside a screen rectangle exactly as a released drag
    /// would, action card included. A test hook; the live gesture goes through
    /// Update.
    /// </summary>
    public void SelectRect(Vector2 screenA, Vector2 screenB)
    {
        HidePopup();
        PartColorSelection.ClearAll();
        ApplyRectSelection(screenA, screenB);
        FinishRect(screenB);
    }

    static string Describe(int parts, int finishes, int decor = 0)
    {
        string dressing = finishes == 0 ? null : finishes == 1 ? "1 veneer/cap" : $"{finishes} veneers/caps";
        string items = decor == 0 ? null : decor == 1 ? "1 decor item" : $"{decor} decor items";
        string text = parts == 0 && (dressing != null || items != null) ? null : parts == 1 ? "1 part" : $"{parts} parts";
        if (dressing != null)
            text = text == null ? dressing : text + " and " + dressing;
        if (items != null)
            text = text == null ? items : text + " and " + items;
        return text;
    }

    // ------------------------------------------------------------------
    // Selection
    // ------------------------------------------------------------------

    /// <summary>
    /// True while a click means "place / pick" for some tool, so a plain
    /// click must not be hijacked for selection.
    /// </summary>
    public bool PlacementArmed
    {
        get
        {
            if (DecorController.OwnsInput)
                return true;

            if (StructureClipboard.StampingActive)
                return true;

            if (UIInteractionState.CurrentExperience == UIInteractionState.Experience.Guided)
            {
                if (_session == null)
                    _session = FindFirstObjectByType<TemplateSession>();
                return _session != null && _session.ActiveTool != GuidedTemplateTool.None;
            }

            if (_freeSession == null)
                _freeSession = FindFirstObjectByType<FreePartSession>();
            if (_freeSession != null && _freeSession.ActiveKind != FreePartKind.None)
                return true;

            return buildController != null && !string.IsNullOrEmpty(buildController.currentPartId);
        }
    }

    /// <summary>
    /// Part under the cursor: beams directly, panels also through their slot
    /// blocker, and the finish's veneers and caps (which have no colliders:
    /// the finish controller tests their plates itself). Whichever is
    /// nearest wins; the dressing gets a hair of preference because it lies
    /// on the very faces it covers. Exactly one of the outputs is set.
    /// </summary>
    bool TryPickPart(out SelectableBeam picked, out FinishPartRef finish)
    {
        picked = null;
        finish = null;
        if (cam == null)
            return false;

        int ghostMask = buildController != null ? buildController.ghostLayerMask.value : 0;
        Ray ray = cam.ScreenPointToRay(Input.mousePosition);

        FinishPartRef dressing = null;
        float dressingDistance = float.PositiveInfinity;
        if (FinishController.Instance != null &&
            FinishController.Instance.TryPickPart(ray, out FinishPartRef candidate, out float d))
        {
            dressing = candidate;
            dressingDistance = d;
        }
        float preference = NeospaceUnits.Mm(1.5f);

        RaycastHit[] hits = Physics.RaycastAll(ray, 500f, ~ghostMask, QueryTriggerInteraction.Ignore);
        System.Array.Sort(hits, (l, r) => l.distance.CompareTo(r.distance));

        foreach (RaycastHit hit in hits)
        {
            Transform t = hit.collider.transform;
            GameObject solid = null;

            var pi = t.GetComponentInParent<PanelInstance>();
            if (pi != null)
            {
                solid = pi.gameObject;
            }
            else
            {
                // A panel blocker sits just in front of its panel; resolve to it.
                var slot = t.GetComponentInParent<PanelSlotHandle>();
                if (slot != null)
                {
                    GameObject panel = slot.panelPlus != null ? slot.panelPlus : slot.panelMinus;
                    if (panel == null)
                        continue; // empty slot helper — look through it
                    solid = panel;
                }
                else
                {
                    Transform root = t.root;
                    if (StructureClipboard.CleanPartId(root.name) != null)
                        solid = root.gameObject;
                }
            }

            if (dressing != null && dressingDistance <= hit.distance + preference)
            {
                finish = dressing;
                return true;
            }
            if (solid == null)
                return false; // some other solid (e.g. the floor) occludes the ray

            picked = EnsureSelectable(solid);
            return true;
        }

        if (dressing != null)
        {
            finish = dressing;
            return true;
        }
        return false;
    }

    SelectableBeam EnsureSelectable(GameObject go)
    {
        var sel = go.GetComponent<SelectableBeam>();
        if (sel == null)
            sel = go.AddComponent<SelectableBeam>();
        if (sel.selectionMaterial == null)
            sel.selectionMaterial = ResolveFallbackSelectionMaterial();
        return sel;
    }

    void ApplyRectSelection(Vector2 a, Vector2 b)
    {
        if (cam == null)
            return;

        Vector2 min = Vector2.Min(a, b);
        Vector2 max = Vector2.Max(a, b);
        int ghostMask = buildController != null ? buildController.ghostLayerMask.value : 0;

        var inRect = new HashSet<SelectableBeam>();

        foreach (SelectableBeam sel in CollectSelectableParts())
        {
            Transform root = PartRootOf(sel);
            if ((ghostMask & (1 << root.gameObject.layer)) != 0)
                continue;

            if (!PartOverlapsMarquee(cam, root, min, max))
                continue;

            inRect.Add(sel);
        }

        // Sync: deselect anything that left the rect, select the newcomers.
        for (int i = _selected.Count - 1; i >= 0; i--)
        {
            SelectableBeam sel = _selected[i];
            if (sel == null || !inRect.Contains(sel))
            {
                if (sel != null)
                    sel.SetSelected(false);
                _selected.RemoveAt(i);
            }
        }
        foreach (SelectableBeam sel in inRect)
        {
            if (!_selected.Contains(sel))
            {
                sel.SetSelected(true);
                _selected.Add(sel);
            }
        }

        // Decor joins the rectangle by the same screen test on its own
        // renderer bounds. Previews, hidden items (Space's "Decor off") and
        // items without geometry are never selectable.
        var decorInRect = new HashSet<DecorInstance>();
        foreach (DecorInstance decor in FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
        {
            if (decor == null || decor.IsPreview || decor.Hidden || decor.Record == null)
                continue;
            if (!decor.TryBounds(out Bounds decorBounds))
                continue;
            if (!BoundsOverlapMarquee(cam, decorBounds, min, max))
                continue;
            decorInRect.Add(decor);
        }
        for (int i = _selectedDecor.Count - 1; i >= 0; i--)
        {
            DecorInstance decor = _selectedDecor[i];
            if (decor == null || !decorInRect.Contains(decor))
                _selectedDecor.RemoveAt(i);
        }
        foreach (DecorInstance decor in decorInRect)
        {
            if (!_selectedDecor.Contains(decor))
                _selectedDecor.Add(decor);
        }
        RefreshDecorOutlines();

        // One selection at a time: the rectangle replaces whatever decor item
        // was picked by a click (DecorController.Select(non-null) in turn
        // cancels this selection), so the two never show together.
        if (HasSelection && DecorController.Instance != null)
            DecorController.Instance.Select(null);

        // Veneers and caps join the rectangle too — that is how several
        // finishes are selected at once to be grouped or coloured. They live
        // in their own selection, so move, copy and delete never see them.
        if (PartColorSelection.Instance != null && FinishController.Instance != null)
        {
            var finishInRect = new HashSet<FinishPartRef>();
            var parts = new List<FinishPartRef>();
            FinishController.Instance.CollectParts(parts);
            foreach (FinishPartRef part in parts)
                if (part != null && PartOverlapsMarquee(cam, part.transform, min, max))
                    finishInRect.Add(part);
            PartColorSelection.Instance.SyncRect(finishInRect);
        }
    }

    /// <summary>
    /// Every selectable placed part: beam roots (V/H/T) and panels. Panels
    /// placed from a prefab without SelectableBeam get one added on the fly so
    /// they highlight and delete exactly like beams.
    /// </summary>
    List<SelectableBeam> CollectSelectableParts()
    {
        var result = new List<SelectableBeam>();

        foreach (SelectableBeam sel in FindObjectsByType<SelectableBeam>(FindObjectsSortMode.None))
        {
            if (sel == null || !sel.gameObject.activeInHierarchy)
                continue;

            bool isPart = StructureClipboard.CleanPartId(sel.transform.root.name) != null ||
                          sel.GetComponentInParent<PanelInstance>() != null;
            if (!isPart)
                continue;

            if (sel.selectionMaterial == null)
                sel.selectionMaterial = ResolveFallbackSelectionMaterial();
            result.Add(sel);
        }

        foreach (PanelInstance pi in FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
        {
            if (pi == null || !pi.gameObject.activeInHierarchy)
                continue;
            if (pi.GetComponent<SelectableBeam>() != null)
                continue;

            var sel = pi.gameObject.AddComponent<SelectableBeam>();
            sel.selectionMaterial = ResolveFallbackSelectionMaterial();
            result.Add(sel);
        }

        return result;
    }

    Material ResolveFallbackSelectionMaterial()
    {
        if (_fallbackSelectionMaterial != null)
            return _fallbackSelectionMaterial;

        foreach (SelectableBeam sel in FindObjectsByType<SelectableBeam>(FindObjectsSortMode.None))
        {
            if (sel != null && sel.selectionMaterial != null)
            {
                _fallbackSelectionMaterial = sel.selectionMaterial;
                break;
            }
        }
        return _fallbackSelectionMaterial;
    }

    /// <summary>
    /// The transform that represents one part. Beams have their SelectableBeam
    /// on the scene-root prefab instance; panels live UNDER PanelsRoot, so the
    /// panel object itself is the part — never its scene root.
    /// </summary>
    public static Transform PartRootOf(SelectableBeam sel)
    {
        var pi = sel.GetComponentInParent<PanelInstance>();
        return pi != null ? pi.transform : sel.transform.root;
    }

    public static Vector3 PartCenter(Transform root)
    {
        if (TryGetPartWorldBounds(root, out Bounds bounds))
            return bounds.center;
        return root.position;
    }

    /// <summary>
    /// True when any part of the object's screen silhouette overlaps the
    /// marquee rectangle — a drag that clips an edge selects the part, not
    /// only a drag that covers its centre.
    /// </summary>
    static bool PartOverlapsMarquee(Camera cam, Transform root, Vector2 rectMin, Vector2 rectMax)
    {
        if (!TryGetPartWorldBounds(root, out Bounds bounds))
            return false;
        return BoundsOverlapMarquee(cam, bounds, rectMin, rectMax);
    }

    /// <summary>
    /// The screen test shared by parts, finishes and decor: the projected
    /// silhouette of the world bounds (its eight corners, those in front of
    /// the camera) overlaps the rectangle.
    /// </summary>
    public static bool BoundsOverlapMarquee(Camera cam, Bounds bounds, Vector2 rectMin, Vector2 rectMax)
    {
        if (cam == null)
            return false;

        Vector3 c = bounds.center;
        Vector3 e = bounds.extents;
        float minX = float.PositiveInfinity;
        float minY = float.PositiveInfinity;
        float maxX = float.NegativeInfinity;
        float maxY = float.NegativeInfinity;
        bool anyInFront = false;

        for (int i = 0; i < 8; i++)
        {
            Vector3 world = c + new Vector3(
                (i & 1) == 0 ? -e.x : e.x,
                (i & 2) == 0 ? -e.y : e.y,
                (i & 4) == 0 ? -e.z : e.z);
            Vector3 screen = cam.WorldToScreenPoint(world);
            if (screen.z <= 0f)
                continue;
            anyInFront = true;
            if (screen.x < minX) minX = screen.x;
            if (screen.y < minY) minY = screen.y;
            if (screen.x > maxX) maxX = screen.x;
            if (screen.y > maxY) maxY = screen.y;
        }

        if (!anyInFront)
            return false;

        return minX <= rectMax.x && maxX >= rectMin.x &&
               minY <= rectMax.y && maxY >= rectMin.y;
    }

    static bool TryGetPartWorldBounds(Transform root, out Bounds bounds)
    {
        bounds = default;
        if (root == null)
            return false;

        Collider[] colliders = root.GetComponentsInChildren<Collider>();
        bool any = false;
        for (int i = 0; i < colliders.Length; i++)
        {
            Collider col = colliders[i];
            if (col == null || !col.enabled)
                continue;
            if (!any)
            {
                bounds = col.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(col.bounds);
            }
        }

        if (any)
            return true;

        Renderer[] renderers = root.GetComponentsInChildren<Renderer>();
        for (int i = 0; i < renderers.Length; i++)
        {
            Renderer r = renderers[i];
            if (r == null || !r.enabled)
                continue;
            if (!any)
            {
                bounds = r.bounds;
                any = true;
            }
            else
            {
                bounds.Encapsulate(r.bounds);
            }
        }

        return any;
    }

    /// <summary>Adds a part to the selection (used by the move gizmo to re-select re-seated panels).</summary>
    public SelectableBeam AddToSelection(GameObject go)
    {
        SelectableBeam sel = EnsureSelectable(go);
        if (!_selected.Contains(sel))
        {
            sel.SetSelected(true);
            _selected.Add(sel);
        }
        return sel;
    }

    /// <summary>Drops destroyed entries so callers can iterate a live list.</summary>
    public void PruneSelection()
    {
        for (int i = _selected.Count - 1; i >= 0; i--)
        {
            if (_selected[i] == null)
                _selected.RemoveAt(i);
        }
        for (int i = _selectedDecor.Count - 1; i >= 0; i--)
        {
            if (_selectedDecor[i] == null)
                _selectedDecor.RemoveAt(i);
        }
    }

    public void HideActionCard() => HidePopup();
    public void ShowActionCard(Vector2 screenPos) => ShowPopup(screenPos);

    /// <summary>A name, code or dimension field has the keyboard.</summary>
    static bool Typing()
    {
        GameObject selected = UnityEngine.EventSystems.EventSystem.current != null
            ? UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject : null;
        return selected != null && selected.activeInHierarchy &&
            (selected.GetComponentInParent<TMP_InputField>() != null || selected.GetComponentInParent<InputField>() != null);
    }

    public void ClearSelection()
    {
        foreach (SelectableBeam sel in _selected)
        {
            if (sel != null)
                sel.SetSelected(false);
        }
        _selected.Clear();
        _selectedDecor.Clear();
        HideDecorOutlines();
    }

    // ------------------------------------------------------------------
    // Decor outlines (one wire box per selected decor item)
    // ------------------------------------------------------------------

    /// <summary>
    /// One accent wire box per selected decor item, refreshed every frame
    /// while selected so it follows a moving support; boxes beyond the
    /// selection are switched off and kept for reuse.
    /// </summary>
    void RefreshDecorOutlines()
    {
        int shown = 0;
        for (int i = 0; i < _selectedDecor.Count; i++)
        {
            DecorInstance decor = _selectedDecor[i];
            if (decor == null)
                continue;
            if (shown >= _decorOutlines.Count)
            {
                if (_decorOutlineMaterial == null)
                    _decorOutlineMaterial = DecorController.CreateOutlineMaterial();
                _decorOutlines.Add(DecorController.CreateOutlineLine(transform, "Decor marquee outline", _decorOutlineMaterial));
            }
            DecorController.DrawOutlineBox(_decorOutlines[shown], decor, Accent);
            shown++;
        }
        for (int i = shown; i < _decorOutlines.Count; i++)
        {
            if (_decorOutlines[i] != null)
                _decorOutlines[i].enabled = false;
        }
    }

    void HideDecorOutlines()
    {
        foreach (LineRenderer line in _decorOutlines)
        {
            if (line != null)
                line.enabled = false;
        }
    }

    // ------------------------------------------------------------------
    // Actions
    // ------------------------------------------------------------------

    void OnCopyClicked()
    {
        var roots = new List<Transform>(_selected.Count);
        foreach (SelectableBeam sel in _selected)
        {
            if (sel != null)
                roots.Add(PartRootOf(sel));
        }

        ClearSelection();
        HidePopup();

        int copied = clipboard != null ? clipboard.CopyFromSelection(roots) : 0;
        if (copied == 0)
            SelectionStatus.Set("Nothing copyable in the selection.", 4f);
    }

    /// <summary>
    /// Delete the selection as one history step: first the decor riding on
    /// the selected parts (the shared DecorScene rule, read while the parts
    /// are still live), then the parts, then any decor the rectangle selected
    /// on its own. Public so the regression can drive it like the Delete key.
    /// </summary>
    public void DeleteSelection()
    {
        var toDelete = new List<SelectableBeam>(_selected);
        var decorToDelete = new List<DecorInstance>(_selectedDecor);
        ClearSelection();
        HidePopup();

        // Decor attached to the parts goes with them. Identities must be read
        // before anything is destroyed or deactivated.
        var supports = new List<Transform>(toDelete.Count);
        foreach (SelectableBeam sel in toDelete)
        {
            if (sel == null)
                continue;
            var panel = sel.GetComponentInParent<PanelInstance>();
            supports.Add(panel != null ? panel.transform : sel.transform.root);
        }
        int decorCount = DecorScene.RemoveAttached(supports, null);

        int count = 0;
        foreach (SelectableBeam sel in toDelete)
        {
            if (sel == null)
                continue;

            var pi = sel.GetComponentInParent<PanelInstance>();
            if (pi != null)
            {
                if (panelSlotManager != null &&
                    panelSlotManager.TryGetSlot(pi.slotId, out PanelSlotHandle slot) && slot != null)
                {
                    panelSlotManager.RemovePanel(slot, pi.side);
                }
                else
                {
                    Destroy(pi.gameObject);
                }
                count++;
                continue;
            }

            var conn = sel.GetComponentInParent<BeamConnections>();
            if (conn != null)
                conn.ReleaseAll();
            Destroy(sel.transform.root.gameObject);
            count++;
        }

        // Decor the rectangle selected on its own. Items that already went
        // with a deleted part are skipped; children of a deleted item stay at
        // their last pose, the way DecorController.DeleteSelected leaves them.
        var loose = new List<DecorInstance>();
        foreach (DecorInstance decor in decorToDelete)
        {
            if (decor != null && decor.gameObject.activeInHierarchy)
                loose.Add(decor);
        }
        if (loose.Count > 0)
        {
            foreach (DecorInstance child in FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            {
                if (child == null || child.IsPreview || child.Record == null || loose.Contains(child))
                    continue;
                foreach (DecorInstance removed in loose)
                {
                    if (child.Record.ParentInstanceId == removed.InstanceId)
                    {
                        child.AttachTo(null);
                        break;
                    }
                }
            }
            decorCount += DecorScene.Remove(loose);
        }

        if (count > 0 && panelSlotManager != null)
            panelSlotManager.RebuildConnectionsAndRescanSlots();

        if (count + decorCount > 0)
            BuildHistory.NotifyChanged();

        SelectionStatus.Set($"Deleted {Describe(count, 0, decorCount)}.", 4f);
    }

    void OnDeselectClicked()
    {
        ClearSelection();
        HidePopup();
        SelectionStatus.Clear();
    }

    /// <summary>The Length action applies to exactly one selected vertical frame.</summary>
    bool CanResizeSelection()
    {
        if (_selected.Count != 1 || _selected[0] == null)
            return false;
        if (_selected[0].GetComponentInParent<PanelInstance>() != null)
            return false;
        return BeamResizeSession.CanResize(PartRootOf(_selected[0]));
    }

    void OnLengthClicked()
    {
        if (!CanResizeSelection())
            return;
        Transform root = PartRootOf(_selected[0]);
        ClearSelection();
        HidePopup();
        if (resize != null)
            resize.Begin(root);
    }

    // ------------------------------------------------------------------
    // Marquee rectangle visual
    // ------------------------------------------------------------------

    void DrawRect(Vector2 a, Vector2 b)
    {
        if (!EnsureCanvas())
            return;

        if (_rect == null)
        {
            var go = new GameObject("MarqueeRect", typeof(RectTransform), typeof(Image));
            go.transform.SetParent(_canvas.transform, false);
            _rect = (RectTransform)go.transform;
            _rect.anchorMin = _rect.anchorMax = new Vector2(0.5f, 0.5f);
            _rect.pivot = Vector2.zero;

            var img = go.GetComponent<Image>();
            img.raycastTarget = false;
            go.AddComponent<Outline>().effectDistance = new Vector2(1.25f, 1.25f);
        }

        // Neutral, hairline marquee in the theme ink — restyled every frame
        // so a theme toggle mid-session can't leave it stale.
        var rectImg = _rect.GetComponent<Image>();
        rectImg.color = new Color(Ink.r, Ink.g, Ink.b, 0.07f);
        _rect.GetComponent<Outline>().effectColor = new Color(Ink.r, Ink.g, Ink.b, 0.6f);

        Vector2 localA = ScreenToCanvasLocal(a);
        Vector2 localB = ScreenToCanvasLocal(b);
        Vector2 min = Vector2.Min(localA, localB);
        Vector2 max = Vector2.Max(localA, localB);

        _rect.gameObject.SetActive(true);
        _rect.SetAsLastSibling();
        _rect.anchoredPosition = min;
        _rect.sizeDelta = max - min;
    }

    void HideRect()
    {
        if (_rect != null)
            _rect.gameObject.SetActive(false);
    }

    // ------------------------------------------------------------------
    // Floating action card
    // ------------------------------------------------------------------

    void ShowPopup(Vector2 screenPos)
    {
        if (!EnsureCanvas())
            return;
        // Colors are baked at build time; a theme toggle just rebuilds the card.
        if (_popup != null && _popupBuiltDark != UIThemeController.IsDarkTheme)
        {
            Destroy(_popup.gameObject);
            _popup = null;
        }
        if (_popup == null)
            BuildPopup();

        if (_popupLabel != null)
            _popupLabel.text = CardLabel();

        // The Length button joins the row only for a single vertical frame;
        // the card stretches and the later buttons slide over to make room.
        bool withLength = CanResizeSelection();
        if (_btnLength != null)
            _btnLength.gameObject.SetActive(withLength);
        if (_btnDelete != null)
            _btnDelete.anchoredPosition = new Vector2(withLength ? 202f : 116f, 12f);
        if (_btnDeselect != null)
            _btnDeselect.anchoredPosition = new Vector2(withLength ? 254f : 168f, 12f);
        _popup.sizeDelta = new Vector2(withLength ? 310f : 224f, 96f);

        PartColorPopover.RefreshIfOpen();

        Vector2 local = ScreenToCanvasLocal(screenPos) + new Vector2(18f, 18f);

        // Clamp inside the canvas so the card is always reachable.
        Rect canvasRect = ((RectTransform)_canvas.transform).rect;
        Vector2 size = _popup.sizeDelta;
        local.x = Mathf.Clamp(local.x, canvasRect.xMin + 8f, canvasRect.xMax - size.x - 8f);
        local.y = Mathf.Clamp(local.y, canvasRect.yMin + 8f, canvasRect.yMax - size.y - 8f);

        _popup.gameObject.SetActive(true);
        _popup.SetAsLastSibling();
        _popup.anchoredPosition = local;
    }

    /// <summary>"3 parts selected", "1 decor selected" or "2 parts · 1 decor selected".</summary>
    string CardLabel()
    {
        string parts = _selected.Count == 1 ? "1 part" : $"{_selected.Count} parts";
        if (_selectedDecor.Count == 0)
            return parts + " selected";
        string decor = $"{_selectedDecor.Count} decor";
        return _selected.Count == 0 ? decor + " selected" : parts + " · " + decor + " selected";
    }

    void HidePopup()
    {
        if (_popup != null)
            _popup.gameObject.SetActive(false);
    }

    bool _popupBuiltDark;

    void BuildPopup()
    {
        _popupBuiltDark = UIThemeController.IsDarkTheme;
        AdoptCardStyle();

        var go = new GameObject("SelectionActions", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(_canvas.transform, false);
        _popup = (RectTransform)go.transform;
        _popup.anchorMin = _popup.anchorMax = new Vector2(0.5f, 0.5f);
        _popup.pivot = Vector2.zero;
        _popup.sizeDelta = new Vector2(224f, 96f);

        var img = go.GetComponent<Image>();
        img.color = Surface;
        StyleCard(img, 1.4f);

        UiPolish.SoftShadow(_popup);

        _popupLabel = CreateText(_popup, "Label", "0 parts selected", 13.5f, Ink, true);
        var labelRt = _popupLabel.rectTransform;
        labelRt.anchorMin = new Vector2(0f, 1f);
        labelRt.anchorMax = new Vector2(1f, 1f);
        labelRt.pivot = new Vector2(0.5f, 1f);
        labelRt.offsetMin = new Vector2(14f, -34f);
        labelRt.offsetMax = new Vector2(-14f, -10f);

        // Copy, Colour and Delete read instantly as glyphs (sheets / palette /
        // bin); Length has no unambiguous icon, so it keeps its word.
        CreatePopupButton("Btn_Copy", "Copy", Accent, Color.white, 12f, 44f, OnCopyClicked, "Copy");
        CreatePopupButton("Btn_Colour", "Colour", Ink, Surface, 64f, 44f, OnColourClicked, "Palette");
        _btnLength = CreatePopupButton("Btn_Length", "Length", Ink, Surface, 116f, 78f, OnLengthClicked);
        _btnDelete = CreatePopupButton("Btn_Delete", "Delete", Danger, Color.white, 116f, 44f, DeleteSelection, "Trash");
        // "×" not "✕": the dingbat is missing from the UI font.
        _btnDeselect = CreatePopupButton("Btn_Deselect", "×", Ink, Surface, 168f, 44f, OnDeselectClicked);

        _popup.gameObject.SetActive(false);
    }

    /// <summary>Colour the selected panels, and every veneer and cap on the selected frames.</summary>
    void OnColourClicked() => PartColorPopover.Open();

    RectTransform _btnLength;
    RectTransform _btnDelete;
    RectTransform _btnDeselect;

    RectTransform CreatePopupButton(string name, string label, Color bg, Color fg,
        float x, float width, UnityEngine.Events.UnityAction onClick, string icon = null)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(_popup, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f);
        rt.pivot = new Vector2(0f, 0f);
        rt.anchoredPosition = new Vector2(x, 12f);
        rt.sizeDelta = new Vector2(width, 40f);

        var img = go.GetComponent<Image>();
        img.color = bg;
        StyleCard(img, 1.8f);

        Button button = go.GetComponent<Button>();
        UiPolish.HoverTint(button);
        button.onClick.AddListener(onClick);

        Sprite glyph = icon != null ? UIIcons.Get(icon) : null;
        if (glyph != null)
        {
            var iconGo = new GameObject("Icon", typeof(RectTransform), typeof(Image));
            iconGo.transform.SetParent(rt, false);
            var iconRt = (RectTransform)iconGo.transform;
            iconRt.anchorMin = iconRt.anchorMax = new Vector2(0.5f, 0.5f);
            iconRt.sizeDelta = new Vector2(20f, 20f);
            var iconImg = iconGo.GetComponent<Image>();
            iconImg.sprite = glyph;
            iconImg.color = fg;
            iconImg.preserveAspect = true;
            iconImg.raycastTarget = false;
            return rt;
        }

        var text = CreateText(rt, "Text", label, 14f, fg, true);
        var textRt = text.rectTransform;
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = Vector2.zero;
        textRt.offsetMax = Vector2.zero;
        text.alignment = TextAlignmentOptions.Center;
        return rt;
    }

    TextMeshProUGUI CreateText(RectTransform parent, string name, string value,
        float size, Color color, bool semiBoldish)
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
        tmp.raycastTarget = false;
        if (semiBoldish)
            tmp.fontStyle = FontStyles.Bold;
        return tmp;
    }

    void StyleCard(Image img, float ppu)
    {
        if (_cardSprite == null)
            return;
        img.sprite = _cardSprite;
        img.type = Image.Type.Sliced;
        img.pixelsPerUnitMultiplier = _cardPpu * ppu;
    }

    void AdoptCardStyle()
    {
        Transform partsPanel = UIChrome.FindPanel(_canvas.transform, "PartsPanel");
        if (partsPanel == null)
            return;

        var img = partsPanel.GetComponent<Image>();
        if (img != null && img.sprite != null)
        {
            _cardSprite = img.sprite;
            _cardPpu = img.pixelsPerUnitMultiplier;
        }

        var text = partsPanel.GetComponentInChildren<TMP_Text>(true);
        if (text != null && text.font != null)
            _font = text.font;
    }

    bool EnsureCanvas()
    {
        if (_canvas != null)
            return true;
        _canvas = FindFirstObjectByType<Canvas>();
        return _canvas != null;
    }

    Vector2 ScreenToCanvasLocal(Vector2 screen)
    {
        var canvasRt = (RectTransform)_canvas.transform;
        Camera uiCam = _canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : _canvas.worldCamera;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(canvasRt, screen, uiCam, out Vector2 local);
        return local;
    }
}
