using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Starts the actual scene preview; the library card never leaves its layout.</summary>
public sealed class DecorCardDrag : MonoBehaviour, IBeginDragHandler, IDragHandler,
    IEndDragHandler, IPointerClickHandler
{
    public DecorAssetDefinition Definition { get; set; }
    bool _dragging;
    bool _scrolling;
    ScrollRect _scroll;

    /// <summary>
    /// In Space the library is a catalogue to browse, not a shelf to place
    /// from: furnishings belong to designs and arrive with each placed one.
    /// </summary>
    const string SpaceNote = "Decor comes with each placed design · add or edit decor in Design";

    public void OnPointerClick(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left || eventData.dragging || Definition == null)
            return;
        if (SpaceModeController.Active)
            SelectionStatus.Set(SpaceNote, 5f);
        else if (Definition.IsAvailable)
            DecorController.Ensure().BeginPlacement(Definition);
        else
            SelectionStatus.Set(Definition.Name + " · " + Definition.AvailabilityMessage, 6f);
    }

    public void OnBeginDrag(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        // Unavailable cards remain useful for scrolling through the inventory.
        // A predominantly vertical gesture also scrolls the library instead of
        // arming an item accidentally while browsing on a touch screen. In
        // Space every card scrolls: nothing is placed from the library there.
        bool inSpace = SpaceModeController.Active;
        Vector2 delta = eventData.position - eventData.pressPosition;
        _scrolling = inSpace || Definition == null || !Definition.IsAvailable || Mathf.Abs(delta.y) > Mathf.Abs(delta.x) * 1.8f && delta.y < 0f;
        if (_scrolling)
        {
            if (inSpace && Definition != null) SelectionStatus.Set(SpaceNote, 5f);
            _scroll = GetComponentInParent<ScrollRect>();
            if (_scroll != null) _scroll.OnBeginDrag(eventData);
            return;
        }
        _dragging = true;
        DecorController.Ensure().BeginPlacement(Definition, true);
    }

    public void OnDrag(PointerEventData eventData)
    {
        if (_scrolling && _scroll != null) _scroll.OnDrag(eventData);
    }

    public void OnEndDrag(PointerEventData eventData)
    {
        if (_scrolling && _scroll != null) _scroll.OnEndDrag(eventData);
        _scrolling = false;
        if (!_dragging) return;
        _dragging = false;
        DecorController.Ensure().EndLibraryDrag(eventData.position);
    }

    void OnDisable()
    {
        if (_dragging && DecorController.Instance != null)
            DecorController.Instance.CancelPlacement();
        _dragging = _scrolling = false;
    }
}
