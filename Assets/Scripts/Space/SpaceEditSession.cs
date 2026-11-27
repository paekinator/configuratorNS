using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// "Edit Piece" from Space Mode: select copies of a piece in the space,
/// press Edit, and the piece's DEFINITION opens in Piece Mode with all the
/// normal build tools. A bar at the top offers the two ways to save:
///
///  - UPDATE ALL COPIES — every instance in the space that uses this
///    definition (not just the selected ones) gets the edited version, and
///    the matching piece in the library is updated too.
///  - MAKE UNIQUE — only the instances that were selected when editing
///    began switch to the edited version (as a new definition named
///    "… (unique)"); all other copies and the library stay untouched.
///
/// Cancel (or the mode button) returns to the space unchanged. Applying is
/// ONE space-history step, so Ctrl/Cmd+Z rolls the whole edit back.
/// </summary>
public class SpaceEditSession : MonoBehaviour
{
    public BuildController buildController;
    public SpaceModeController modeController;
    public SpaceInteractionController interaction;
    public SpaceHistory history;

    public bool IsEditing => _editing;

    bool _editing;
    bool _busy;
    string _originalCode;
    string _pieceName;
    string _pendingLibraryRecordId;
    readonly List<SpaceInstance> _targets = new List<SpaceInstance>();

    // Editing bar UI
    RectTransform _bar;
    TextMeshProUGUI _barLabel;
    TextMeshProUGUI _updateLabel;
    Sprite _cardSprite;
    float _cardPpu = 1f;
    TMP_FontAsset _font;

    static Color Accent => UIThemeController.AccentColor;
    static Color Ink => UIThemeController.InkColor;
    static Color Surface => UIThemeController.SurfaceColor;
    static Color Card => UIThemeController.CardColor;

    void OnEnable() => UIThemeController.ThemeChanged += RestyleBar;
    void OnDisable() => UIThemeController.ThemeChanged -= RestyleBar;

    // ------------------------------------------------------------------
    // Pure edit semantics (unit-tested by SpaceCodeSelfTest)
    // ------------------------------------------------------------------

    /// <summary>
    /// Returns a new state list with the edit applied.
    /// UPDATE ALL: every instance whose code equals <paramref name="originalCode"/>
    /// switches to <paramref name="newCode"/> / <paramref name="newPrice"/>.
    /// MAKE UNIQUE: only the instances at <paramref name="targetIndices"/>
    /// switch, and they take <paramref name="uniqueName"/>; everything else
    /// is untouched.
    /// </summary>
    public static List<SpaceHistory.InstanceState> ApplyEdit(
        List<SpaceHistory.InstanceState> states,
        HashSet<int> targetIndices,
        string originalCode,
        string newCode,
        float newPrice,
        string uniqueName,
        bool updateAll)
    {
        var result = new SpaceHistory.SceneState();
        result.DecorIncluded = states is SpaceHistory.SceneState scene && scene.DecorIncluded;
        result.Decor.AddRange(DecorRecord.Copy(SpaceHistory.DecorOf(states)));
        for (int i = 0; i < states.Count; i++)
        {
            SpaceHistory.InstanceState s = states[i];
            bool affected = updateAll
                ? s.Code == originalCode
                : targetIndices != null && targetIndices.Contains(i);

            if (affected)
            {
                s.Code = newCode;
                s.Price = newPrice;
                if (!updateAll && !string.IsNullOrEmpty(uniqueName))
                    s.PieceName = uniqueName;
                if (!string.IsNullOrEmpty(s.InstanceId))
                    result.RegenerateDecorFor.Add(s.InstanceId);
            }
            result.Add(s);
        }
        // A re-issued design brings the edited design's furnishings: the
        // decor that rode on the affected copies (and anything parented to
        // it) leaves the state and is spawned again from the new code when
        // the space is rebuilt. Room decor and other designs' decor stay.
        if (result.RegenerateDecorFor.Count > 0)
        {
            HashSet<string> gone = DecorScene.AttachedIds(result.Decor, null, result.RegenerateDecorFor);
            result.Decor.RemoveAll(record => gone.Contains(record.InstanceId));
        }
        return result;
    }

    // ------------------------------------------------------------------
    // Session lifecycle
    // ------------------------------------------------------------------

    /// <summary>All selected instances must share one code (caller checks).</summary>
    public void BeginEdit(List<SpaceInstance> selected)
    {
        if (_editing || _busy || selected == null || selected.Count == 0)
            return;

        _originalCode = selected[0].code;
        _pieceName = selected[0].pieceName;
        _pendingLibraryRecordId = null;
        _targets.Clear();
        _targets.AddRange(selected);

        StartCoroutine(BeginRoutine());
    }

    IEnumerator BeginRoutine()
    {
        _busy = true;

        ConfigurationCodeValidation check = ConfigurationCode.Validate(_originalCode);
        if (!check.IsValid)
        {
            SelectionStatus.Set("This design can't be customised: " + check.Error, 6f);
            _busy = false;
            yield break;
        }

        modeController.ExitSpaceMode();
        yield return null;   // builder systems wake up

        var restorer = ConfigurationCode.GetOrCreateRestorer(buildController);
        bool done = false;
        ConfigurationRestorer.Report restoreReport = default;
        restorer.Restore(check.Model, report => { restoreReport = report; done = true; });
        while (!done)
            yield return null;

        if (!restoreReport.Succeeded)
        {
            // The original builder objects are retained by the restorer, and
            // the space instances have not changed. Return without opening an edit.
            modeController.EnterSpaceMode();
            float deadline = Time.unscaledTime + 3f;
            while (!SpaceModeController.Active && Time.unscaledTime < deadline)
                yield return null;
            _busy = false;
            _targets.Clear();
            SelectionStatus.Set(restoreReport.Summary, 8f);
            yield break;
        }

        _editing = true;
        _busy = false;
        ShowBar();
        SelectionStatus.Set(
            $"Editing \"{_pieceName}\" · change it with the normal tools, " +
            "then choose above how to save it back to your space.", 8f);
    }

    public void ApplyUpdateAll() => Apply(updateAll: true);
    public void ApplyMakeUnique() => Apply(updateAll: false);

    void Apply(bool updateAll)
    {
        if (!_editing || _busy)
            return;

        var restorer = FindFirstObjectByType<ConfigurationRestorer>();
        if ((BuildHistory.Instance != null && BuildHistory.Instance.IsRestoring) ||
            (restorer != null && restorer.IsRunning))
        {
            SelectionStatus.Set("Wait for the current change to finish before applying the edit.", 5f);
            return;
        }

        ConfigurationModel model;
        string newCode;
        try
        {
            model = ConfigurationCapture.Capture(buildController);
            if (model.Beams.Count == 0 && model.Panels.Count == 0)
            {
                SelectionStatus.Set("The grid is empty · the design needs at least one part.", 4f);
                return;
            }
            newCode = ConfigurationCode.Encode(model);
        }
        catch (System.Exception error)
        {
            SelectionStatus.Set("Could not apply this edit. Your edit stays open. " + error.Message, 8f);
            return;
        }

        var stats = FindFirstObjectByType<UIBuildStats>();
        if (stats != null) stats.RefreshNow();
        BuildPartSummary summary = stats != null ? stats.Summary : null;
        float newPrice = summary != null ? (float)summary.TotalPrice : 0f;

        // Map target instance refs to indices in the live instance list.
        var targetIndices = new HashSet<int>();
        IReadOnlyList<SpaceInstance> all = interaction.Instances;
        for (int i = 0; i < all.Count; i++)
            if (_targets.Contains(all[i]))
                targetIndices.Add(i);

        List<SpaceHistory.InstanceState> newStates = ApplyEdit(
            interaction.CurrentStates(), targetIndices, _originalCode,
            newCode, newPrice, _pieceName + " (unique)", updateAll);

        int affected = updateAll
            ? CountByCode(interaction.CurrentStates(), _originalCode)
            : targetIndices.Count;

        if (updateAll)
        {
            _busy = true;
            SelectionStatus.Set("Saving the library update on this device… keep this window open.", 0f);
            UpdateLibraryPiece(newCode, model, summary, error =>
            {
                if (this == null) return;
                _busy = false;
                if (error != null)
                {
                    SelectionStatus.Set("Library save not confirmed. Your edit stays open. " + error, 12f);
                    FindFirstObjectByType<ConfigurationCodeUI>()?.ShowShareDialog(
                        "Save backup code", newCode,
                        "The library update was not confirmed. Copy and keep this code before closing.");
                    return;
                }
                CompleteApply(newStates, affected, updateAll);
            });
            return;
        }

        CompleteApply(newStates, affected, updateAll);
    }

    void CompleteApply(List<SpaceHistory.InstanceState> newStates, int affected, bool updateAll)
    {
        _editing = false;
        HideBar();
        StartCoroutine(ReturnRoutine(newStates, affected, updateAll));
    }

    IEnumerator ReturnRoutine(List<SpaceHistory.InstanceState> newStates,
        int affected, bool updateAll)
    {
        _busy = true;

        modeController.EnterSpaceMode();
        float deadline = Time.unscaledTime + 3f;
        while (!SpaceModeController.Active && Time.unscaledTime < deadline)
            yield return null;

        bool done = false;
        interaction.RebuildFromStates(newStates, () => done = true);
        while (!done)
            yield return null;

        history.Record(interaction.CurrentStates());
        _busy = false;

        SelectionStatus.Set(updateAll
            ? $"Updated {affected} cop{(affected == 1 ? "y" : "ies")} of \"{_pieceName}\" · Ctrl+Z (Cmd+Z) undoes the edit."
            : $"Made {affected} cop{(affected == 1 ? "y" : "ies")} unique · the other copies kept the old design.", 7f);
    }

    public void CancelEdit()
    {
        if (!_editing || _busy)
            return;
        _editing = false;
        HideBar();
        StartCoroutine(CancelRoutine());
    }

    IEnumerator CancelRoutine()
    {
        _busy = true;
        modeController.EnterSpaceMode();
        float deadline = Time.unscaledTime + 3f;
        while (!SpaceModeController.Active && Time.unscaledTime < deadline)
            yield return null;
        _busy = false;
        SelectionStatus.Set("Back to your space · nothing was changed.", 4f);
    }

    static int CountByCode(List<SpaceHistory.InstanceState> states, string code)
    {
        int n = 0;
        foreach (SpaceHistory.InstanceState s in states)
            if (s.Code == code)
                n++;
        return n;
    }

    /// <summary>Keep the library in step: the piece with the old code takes the edit.</summary>
    void UpdateLibraryPiece(string newCode, ConfigurationModel model, BuildPartSummary summary, System.Action<string> completed)
    {
        try
        {
            foreach (PieceLibrary.PieceRecord record in PieceLibrary.LoadAll())
            {
                if (record.code != _originalCode && record.id != _pendingLibraryRecordId)
                    continue;

                // A failed browser flush may already change the in-memory file's code.
                // Retain its ID so retry still confirms that record instead of skipping it.
                _pendingLibraryRecordId = record.id;
                record.code = newCode;
                record.modifiedUtc = PieceLibrary.NowUtc();
                // This is the same freshly captured summary used for the
                // space instances above, before any asynchronous save work.
                record.beamCount = summary != null ? summary.FrameCount : model.Beams.Count;
                record.panelCount = summary != null ? summary.PanelCount : model.Panels.Count;
                record.finishCount = summary != null ? summary.FinishCount : 0;
                record.price = summary != null ? (float)summary.TotalPrice : 0f;

                if (StructureBounds.TryCompute(buildController, out StructureBounds.Info info))
                {
                    record.widthMm = Mathf.RoundToInt(info.WidthMm);
                    record.depthMm = Mathf.RoundToInt(info.DepthMm);
                    record.heightMm = Mathf.RoundToInt(info.HeightMm);
                }

                Texture2D thumb = null;
                try
                {
                    Camera cam = buildController != null && buildController.cam != null
                        ? buildController.cam : Camera.main;
                    // Same plain framing the block library uses for its cards.
                    thumb = ThumbnailCapture.Plain(cam);
                    if (thumb != null)
                    {
                        PieceLibrary.SaveThumbnail(record.id, thumb);
                        record.hasThumbnail = true;
                    }
                }
                catch (System.Exception error)
                {
                    // A thumbnail is optional; the recoverable configuration is the save contract.
                    Debug.LogWarning("[Space edit] Thumbnail could not be updated: " + error.Message);
                }
                finally
                {
                    if (thumb != null) Destroy(thumb);
                }

                PieceLibrary.SaveConfirmed(record, completed);
                return;
            }
            // Shared/imported pieces may have no corresponding record on this device.
            completed(_pendingLibraryRecordId == null ? null : "The library record could not be read for retry. Keep a backup code before closing.");
        }
        catch (System.Exception error)
        {
            completed(error.Message);
        }
    }

    // ------------------------------------------------------------------
    // Editing bar (top-centre card in Piece Mode)
    // ------------------------------------------------------------------

    void ShowBar()
    {
        if (_bar == null)
            BuildBar();
        if (_bar == null)
            return;

        int copies = CountByCode(interaction.CurrentStates(), _originalCode);
        _barLabel.text = $"Customising \"{_pieceName}\" · {copies} cop{(copies == 1 ? "y" : "ies")} in your space";
        _updateLabel.text = copies == 1 ? "Update it" : $"Update all {copies}";
        _bar.gameObject.SetActive(true);
        _bar.SetAsLastSibling();
    }

    void HideBar()
    {
        if (_bar != null)
            _bar.gameObject.SetActive(false);
    }

    void BuildBar()
    {
        Canvas canvas = FindFirstObjectByType<Canvas>();
        if (canvas == null)
            return;

        AdoptCardStyle(canvas);

        var go = new GameObject("PieceEditBar", typeof(RectTransform), typeof(Image));
        go.transform.SetParent(canvas.transform, false);
        _bar = (RectTransform)go.transform;
        _bar.anchorMin = _bar.anchorMax = new Vector2(0.5f, 1f);
        _bar.pivot = new Vector2(0.5f, 1f);
        _bar.anchoredPosition = new Vector2(0f, -96f);
        _bar.sizeDelta = new Vector2(700f, 64f);

        var img = go.GetComponent<Image>();
        img.color = Card;
        StyleCard(img, 1.4f);

        UiPolish.SoftShadow(_bar);

        _barLabel = CreateText(_bar, "Label", "", 13f, Ink, true);
        var labelRt = _barLabel.rectTransform;
        labelRt.anchorMin = new Vector2(0f, 0f);
        labelRt.anchorMax = new Vector2(0f, 1f);
        labelRt.pivot = new Vector2(0f, 0.5f);
        labelRt.anchoredPosition = new Vector2(18f, 0f);
        labelRt.sizeDelta = new Vector2(280f, 0f);
        _barLabel.alignment = TextAlignmentOptions.MidlineLeft;
        _barLabel.overflowMode = TextOverflowModes.Ellipsis;

        // "Save as new design" rather than "Make unique": it says what you
        // get — a design of your own, with only the selected copies switched.
        _updateLabel = BarButton("Btn_UpdateAll", "Update all", Accent, Color.white, -262f, 118f, ApplyUpdateAll);
        BarButton("Btn_MakeUnique", "Save as new design", Surface, Ink, -100f, 150f, ApplyMakeUnique);
        BarButton("Btn_CancelEdit", "Cancel", Ink, Surface, -14f, 74f, CancelEdit);

        _bar.gameObject.SetActive(false);
        RestyleBar();
    }

    void RestyleBar()
    {
        if (_bar == null)
            return;
        if (_bar.TryGetComponent(out Image bg))
            bg.color = Card;
        if (_barLabel != null)
            _barLabel.color = Ink;
        PaintBarButton("Btn_UpdateAll", Accent, Color.white);
        PaintBarButton("Btn_MakeUnique", Surface, Ink);
        PaintBarButton("Btn_CancelEdit", Ink, Surface);
    }

    void PaintBarButton(string name, Color bg, Color fg)
    {
        Transform t = _bar.Find(name);
        if (t == null)
            return;
        if (t.TryGetComponent(out Image img))
            img.color = bg;
        var text = t.GetComponentInChildren<TextMeshProUGUI>(true);
        if (text != null)
            text.color = fg;
    }

    TextMeshProUGUI BarButton(string name, string label, Color bg, Color fg,
        float right, float width, UnityEngine.Events.UnityAction onClick)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.transform.SetParent(_bar, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = rt.anchorMax = new Vector2(1f, 0.5f);
        rt.pivot = new Vector2(1f, 0.5f);
        rt.anchoredPosition = new Vector2(right, 0f);
        rt.sizeDelta = new Vector2(width, 40f);

        var img = go.GetComponent<Image>();
        img.color = bg;
        StyleCard(img, 1.8f);

        Button button = go.GetComponent<Button>();
        UiPolish.HoverTint(button);
        button.onClick.AddListener(onClick);

        TextMeshProUGUI text = CreateText(rt, "Text", label, 12.5f, fg, true);
        var textRt = text.rectTransform;
        textRt.anchorMin = Vector2.zero;
        textRt.anchorMax = Vector2.one;
        textRt.offsetMin = Vector2.zero;
        textRt.offsetMax = Vector2.zero;
        text.alignment = TextAlignmentOptions.Center;
        return text;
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
        tmp.raycastTarget = false;
        if (bold)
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

    void AdoptCardStyle(Canvas canvas)
    {
        Transform partsPanel = UIChrome.FindPanel(canvas.transform, "PartsPanel");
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
}
