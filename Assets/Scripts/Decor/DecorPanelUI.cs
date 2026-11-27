using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shared by both workspaces. Like BlocksPanelUI, all layout is baked by the
/// UI builder; runtime only fills the catalogue and wires contextual controls.
/// </summary>
public sealed class DecorPanelUI : MonoBehaviour
{
    public TMP_InputField search;
    public TMP_Dropdown category;
    public TextMeshProUGUI inventoryLabel;
    public Button missingButton;
    public TextMeshProUGUI message;
    public ScrollRect galleryScroll;
    public RectTransform gallery;
    public GameObject cardTemplate;
    public GameObject selectionPanel;
    public TextMeshProUGUI selectionName;
    public TextMeshProUGUI selectionDetails;
    public Button browseButton;
    public Button moveButton;
    public Button rotateButton;
    public Button duplicateButton;
    public Button deleteButton;
    public Button smallerButton;
    public Button largerButton;
    public TMP_Dropdown variants;
    public TMP_Dropdown tint;
    /// <summary>
    /// Caption beside <see cref="variants"/>: "Size" when the family's choices
    /// swap geometry, "Variant" when they swap materials. Baked by
    /// ConfiguratorUIBuilder next to the picker, outside the strip's mask.
    /// </summary>
    public TMP_Text variantsLabel;
    /// <summary>
    /// Space's "Decor on / Decor off" view toggle in the Filters column. Baked
    /// by ConfiguratorUIBuilder; Design never shows it.
    /// </summary>
    public Button spaceDecorToggle;
    /// <summary>
    /// Space's one-line explanation in place of the library: decor comes with
    /// each placed design and is edited in Design. Baked by ConfiguratorUIBuilder.
    /// </summary>
    public TMP_Text spaceNote;

    public static readonly string[] CardControls = { "Thumb", "Thumb/Image", "Thumb/Unavailable", "Name", "Details", "Availability" };
    readonly List<string> _categories = new List<string>();
    readonly List<string> _variantIds = new List<string>();
    readonly List<Color?> _tints = new List<Color?>();
    DecorInstance _lastSelection;
    Color? _shownTint;
    bool _tintInitialized;
    bool _browse;
    bool _showMissing;
    int _matches;
    int _ready;
    int _shownMissingCount = -1;
    float _lastViewportWidth;

    void Awake()
    {
        if (search != null) search.onValueChanged.AddListener(_ => ShowLibrary());
        if (category != null) category.onValueChanged.AddListener(_ => ShowLibrary());
        Wire(browseButton, ShowLibrary);
        Wire(missingButton, ShowMissing);
        Wire(moveButton, () => DecorController.Ensure().MoveSelected());
        Wire(rotateButton, () => DecorController.Ensure().RotateSelected(15f));
        Wire(duplicateButton, () => DecorController.Ensure().DuplicateSelected());
        Wire(deleteButton, () => DecorController.Ensure().DeleteSelected());
        Wire(smallerButton, () => DecorController.Ensure().ResizeSelected(1f / 1.1f));
        Wire(largerButton, () => DecorController.Ensure().ResizeSelected(1.1f));
        if (variants != null) variants.onValueChanged.AddListener(SelectVariant);
        if (tint != null) tint.onValueChanged.AddListener(SelectTint);
        Wire(spaceDecorToggle, SpaceDecorVisibility.Toggle);
    }

    void OnEnable()
    {
        DecorController.Changed += RefreshSelection;
        SpaceDecorVisibility.Changed += RefreshMode;
        SpaceModeController.ModeChanged += HandleModeChanged;
        _browse = false;
        RebuildCategories();
        Refresh();
        RefreshMode();
    }

    void OnDisable()
    {
        DecorController.Changed -= RefreshSelection;
        SpaceDecorVisibility.Changed -= RefreshMode;
        SpaceModeController.ModeChanged -= HandleModeChanged;
    }

    void HandleModeChanged(bool spaceActive) => RefreshMode();

    /// <summary>
    /// Space shows decor read-only: it arrives with each placed design and is
    /// edited in Design. The one rule every mode-dependent control consults,
    /// so RefreshMode and RefreshSelection can never disagree about a page.
    /// </summary>
    static bool ViewOnly => SpaceModeController.Active;

    /// <summary>
    /// Lay the Filters column out for the current mode: the library controls
    /// in Design, the note and the "Decor on / off" toggle in Space. The body
    /// (gallery, message, note, selection strip) follows in RefreshSelection,
    /// which knows whether an item is selected.
    /// </summary>
    void RefreshMode()
    {
        bool viewOnly = ViewOnly;
        if (search != null) search.gameObject.SetActive(!viewOnly);
        if (category != null) category.gameObject.SetActive(!viewOnly);
        if (spaceDecorToggle != null)
        {
            spaceDecorToggle.gameObject.SetActive(viewOnly);
            var caption = spaceDecorToggle.GetComponentInChildren<TMP_Text>(true);
            if (caption != null) caption.text = SpaceDecorVisibility.Label;
        }
        RefreshSelection();
    }

    void LateUpdate()
    {
        if (galleryScroll != null && galleryScroll.viewport != null &&
            !Mathf.Approximately(_lastViewportWidth, galleryScroll.viewport.rect.width))
            FitColumns();
    }

    void RebuildCategories()
    {
        if (category == null) return;
        int previous = category.value;
        _categories.Clear();
        _categories.Add("All categories");
        foreach (string value in DecorLibrary.Categories) _categories.Add(value);
        category.ClearOptions();
        category.AddOptions(_categories);
        category.SetValueWithoutNotify(Mathf.Clamp(previous, 0, _categories.Count - 1));
        category.RefreshShownValue();
    }

    public void ShowLibrary()
    {
        _browse = true;
        _showMissing = false;
        Refresh();
    }

    void ShowMissing()
    {
        _browse = true;
        _showMissing = true;
        Refresh();
    }

    public void Refresh()
    {
        if (gallery == null || cardTemplate == null) return;
        for (int i = gallery.childCount - 1; i >= 0; i--)
        {
            GameObject child = gallery.GetChild(i).gameObject;
            child.SetActive(false);
            Destroy(child);
        }
        _matches = _ready = 0;
        string selectedCategory = category != null && category.value > 0 && category.value < _categories.Count
            ? _categories[category.value] : null;
        if (_showMissing)
        {
            foreach (DecorInstance instance in FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
                if (!instance.IsPreview && instance.IsMissing && !instance.IsLoading)
                {
                    AddMissingCard(instance);
                    _matches++;
                }
        }
        else
            foreach (DecorAssetDefinition definition in DecorLibrary.Search(search != null ? search.text : null, selectedCategory))
            {
                AddCard(definition);
                _matches++;
            }
        foreach (DecorAssetDefinition definition in DecorLibrary.Entries)
            if (definition.IsAvailable) _ready++;
        _shownMissingCount = _showMissing ? _matches : -1;
        if (inventoryLabel != null)
            inventoryLabel.text = $"{_matches} items · {_ready} available";
        if (galleryScroll != null) galleryScroll.verticalNormalizedPosition = 1f;
        FitColumns();
        RefreshSelection();
    }

    void FitColumns()
    {
        if (galleryScroll == null || galleryScroll.viewport == null || gallery == null) return;
        var grid = gallery.GetComponent<GridLayoutGroup>();
        if (grid == null) return;
        _lastViewportWidth = galleryScroll.viewport.rect.width;
        grid.constraintCount = Mathf.Max(1, Mathf.FloorToInt(
            (_lastViewportWidth - grid.padding.horizontal + grid.spacing.x) / (grid.cellSize.x + grid.spacing.x)));
    }

    void AddCard(DecorAssetDefinition definition)
    {
        GameObject card = Instantiate(cardTemplate, gallery);
        card.name = "Decor_" + definition.Id;
        SetText(card.transform, "Name", definition.Name);
        SetText(card.transform, "Details", definition.ShowDimensions && definition.Variants != null
            ? definition.Category + " · " + (definition.Variants.Length + 1) + " sizes"
            : definition.Category);
        SetText(card.transform, "Availability", definition.IsAvailable ? "Drag to place" : "Asset required");
        var thumbnail = card.transform.Find("Thumb/Image").GetComponent<Image>();
        Sprite sprite = definition.Thumbnail;
        thumbnail.sprite = sprite;
        thumbnail.enabled = sprite != null;
        Transform unavailable = card.transform.Find("Thumb/Unavailable");
        unavailable.gameObject.SetActive(sprite == null);
        unavailable.GetComponent<TextMeshProUGUI>().text = definition.IsAvailable ? "Preview\nunavailable" : "Asset\nrequired";
        card.GetComponent<DecorCardDrag>().Definition = definition;
        var hover = card.GetComponent<UIHoverStatus>();
        if (hover != null)
            hover.hint = definition.IsAvailable
                ? definition.Name + " · " + PlacementLabel(definition.Placement) + " · drag into the scene"
                : definition.Name + " · " + definition.AvailabilityMessage;
        card.SetActive(true);
    }

    void RefreshSelection()
    {
        DecorController controller = DecorController.Instance;
        DecorInstance selected = controller != null ? controller.Selected : null;
        if (_lastSelection != selected)
        {
            _lastSelection = selected;
            _browse = false;
            RefreshVariants(selected);
            _tintInitialized = false;
        }
        bool edit = selected != null && !_browse && !controller.IsPlacing;
        bool loading = controller != null && controller.IsLoading;
        _ready = DecorLibrary.AvailableCount;
        // A referenced prefab can fail asynchronously. Update existing cards
        // in place so their labels remain truthful without destroying a drag.
        if (gallery != null)
            foreach (Transform card in gallery)
            {
                DecorAssetDefinition entry = card.GetComponent<DecorCardDrag>()?.Definition;
                if (entry == null) continue;
                SetText(card, "Availability", entry.IsAvailable ? "Drag to place" : "Asset required");
            }
        int missing = 0;
        foreach (DecorInstance instance in FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!instance.IsPreview && instance.IsMissing && !instance.IsLoading) missing++;
        if (_showMissing && missing != _shownMissingCount)
        {
            Refresh();
            return;
        }
        // Space keeps the library, its counts and the missing-item route out
        // of sight: decor is browsed and placed in Design.
        bool viewOnly = ViewOnly;
        if (missingButton != null)
        {
            missingButton.gameObject.SetActive(!viewOnly && missing > 0 && !loading);
            missingButton.GetComponentInChildren<TextMeshProUGUI>().text = $"{missing} unavailable saved items · View";
        }
        if (inventoryLabel != null)
        {
            inventoryLabel.gameObject.SetActive(!viewOnly && (missing == 0 || loading));
            inventoryLabel.text = loading ? "Loading decor…" : $"{_matches} items · {_ready} available";
        }
        if (selectionPanel != null) selectionPanel.SetActive(edit);
        if (galleryScroll != null) galleryScroll.gameObject.SetActive(!edit && !viewOnly);
        if (message != null)
        {
            message.gameObject.SetActive(!edit && !viewOnly && _matches == 0);
            message.text = _showMissing ? "No unavailable saved items. Search to return to the decor library."
                : "No decor matches your search. Try another name, category or keyword.";
        }
        if (spaceNote != null) spaceNote.gameObject.SetActive(viewOnly && !edit);
        if (!edit) return;
        DecorAssetDefinition definition = selected.Definition;
        selectionName.text = definition != null ? definition.Name : selected.AssetId;
        selectionDetails.text = viewOnly
            ? "Part of the placed design · edit decor in Design"
            : selected.IsMissing
                ? "Asset unavailable · saved placement retained. You can remove it or keep it for later."
                : "Move · M    Rotate · R    Duplicate · Ctrl+D    Delete · Del    Undo · Ctrl+Z";
        if (!viewOnly && !selected.IsMissing && definition != null && definition.ShowDimensions)
        {
            Vector3 size = Vector3.Scale(definition.GetSizeMm(selected.Record.VariantId), selected.transform.localScale);
            string sizeName = definition.FindVariant(selected.Record.VariantId)?.Name ?? definition.DefaultVariantName;
            selectionDetails.text = $"{sizeName} · {Mathf.RoundToInt(size.x)} × {Mathf.RoundToInt(size.z)} mm (width × length)";
        }
        // In Space a clicked item shows its name and details only: the
        // geometric operations, size and colour choices belong to Design.
        bool editable = !selected.IsMissing && !viewOnly;
        moveButton.interactable = rotateButton.interactable = duplicateButton.interactable = editable;
        deleteButton.interactable = !viewOnly;
        smallerButton.interactable = largerButton.interactable = editable;
        if (browseButton != null) browseButton.gameObject.SetActive(!viewOnly);
        bool resize = editable && definition != null && definition.AllowResize;
        smallerButton.gameObject.SetActive(resize);
        largerButton.gameObject.SetActive(resize);
        bool choices = editable && _variantIds.Count > 1;
        if (variants != null) variants.gameObject.SetActive(choices);
        if (variantsLabel != null)
        {
            variantsLabel.gameObject.SetActive(choices);
            variantsLabel.text = SwapsGeometry(definition) ? "Size" : "Variant";
        }
        if (tint != null)
        {
            tint.gameObject.SetActive(editable && definition != null && definition.SupportsColor);
            RefreshTint(selected);
        }
    }

    /// <summary>
    /// True when at least one of the family's choices swaps a model root
    /// (a mattress in Queen, King or Single) rather than a material.
    /// </summary>
    static bool SwapsGeometry(DecorAssetDefinition definition)
    {
        if (definition == null || definition.Variants == null) return false;
        foreach (DecorMaterialVariant variant in definition.Variants)
            if (variant != null && !string.IsNullOrEmpty(variant.ModelRoot)) return true;
        return false;
    }

    void AddMissingCard(DecorInstance instance)
    {
        GameObject card = Instantiate(cardTemplate, gallery);
        card.name = "MissingDecor_" + instance.InstanceId;
        SetText(card.transform, "Name", instance.Definition != null ? instance.Definition.Name : instance.AssetId);
        SetText(card.transform, "Details", "Saved placement retained");
        SetText(card.transform, "Availability", "Select to review or remove");
        card.transform.Find("Thumb/Image").GetComponent<Image>().enabled = false;
        card.transform.Find("Thumb/Unavailable").gameObject.SetActive(true);
        SetText(card.transform, "Thumb/Unavailable", "Asset\nmissing");
        card.GetComponent<Button>().onClick.AddListener(() => DecorController.Ensure().Select(instance));
        var hover = card.GetComponent<UIHoverStatus>();
        if (hover != null) hover.hint = "Saved item " + instance.AssetId + " · its placement is preserved until the model is available.";
        card.SetActive(true);
    }

    void RefreshVariants(DecorInstance selected)
    {
        _variantIds.Clear();
        if (variants == null) return;
        _variantIds.Add(string.Empty);
        var names = new List<string> { "Default" };
        DecorAssetDefinition definition = selected != null ? selected.Definition : null;
        if (definition != null && !string.IsNullOrWhiteSpace(definition.DefaultVariantName))
            names[0] = definition.DefaultVariantName;
        if (definition != null && definition.Variants != null)
            foreach (DecorMaterialVariant variant in definition.Variants)
            {
                if (variant == null || string.IsNullOrEmpty(variant.Id)) continue;
                _variantIds.Add(variant.Id);
                names.Add(variant.Name);
            }
        string savedVariant = selected != null && selected.Record != null ? selected.Record.VariantId : null;
        if (!string.IsNullOrEmpty(savedVariant) && !_variantIds.Contains(savedVariant))
        {
            _variantIds.Add(savedVariant);
            names.Add("Unavailable variant · " + savedVariant);
        }
        variants.ClearOptions();
        variants.AddOptions(names);
        int index = _variantIds.IndexOf(savedVariant ?? string.Empty);
        variants.SetValueWithoutNotify(Mathf.Max(0, index));
        variants.RefreshShownValue();
    }

    void SelectVariant(int index)
    {
        if (index >= 0 && index < _variantIds.Count)
            DecorController.Ensure().SetVariant(_variantIds[index]);
    }

    void RefreshTint(DecorInstance selected)
    {
        if (tint == null || selected.Record == null) return;
        DecorRecord record = selected.Record;
        Color? current = record.HasTint
            ? new Color(record.TintR, record.TintG, record.TintB, record.TintA) : (Color?)null;
        if (_tintInitialized && current.Equals(_shownTint)) return;
        _shownTint = current;
        _tintInitialized = true;
        _tints.Clear();
        _tints.Add(null);
        var labels = new List<string> { "Colour · Original" };
        int selectedIndex = 0;
        // Reuse the configurator's authored opaque palette. Frost belongs to
        // structural panels and cannot make an arbitrary decor material translucent.
        foreach (FinishStyle.Swatch swatch in FinishStyle.Swatches)
        {
            if (swatch.Frosted || swatch.PanelOnly) continue;
            if (current.HasValue && current.Value == swatch.Color) selectedIndex = _tints.Count;
            _tints.Add(swatch.Color);
            labels.Add("Colour · " + swatch.Label);
        }
        if (current.HasValue && selectedIndex == 0)
        {
            selectedIndex = _tints.Count;
            _tints.Add(current);
            labels.Add("Custom saved colour");
        }
        tint.ClearOptions();
        tint.AddOptions(labels);
        tint.SetValueWithoutNotify(selectedIndex);
        tint.RefreshShownValue();
    }

    void SelectTint(int index)
    {
        if (index >= 0 && index < _tints.Count)
            DecorController.Ensure().SetTint(_tints[index]);
    }

    static string PlacementLabel(DecorPlacement placement)
    {
        if ((placement & DecorPlacement.Wall) != 0) return "wall mounted";
        if ((placement & DecorPlacement.Surface) != 0) return "surface placement";
        return "floor placement";
    }

    static void SetText(Transform card, string path, string value) => card.Find(path).GetComponent<TextMeshProUGUI>().text = value;
    static void Wire(Button button, UnityEngine.Events.UnityAction action)
    {
        if (button != null) button.onClick.AddListener(action);
    }
}
