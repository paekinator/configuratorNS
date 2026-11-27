using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Gets the dock out of the way, so the scene can be looked at.
///
/// The control existed long before the behaviour did: the builder has been
/// baking a chevron above the dock for several revisions, and clicking it did
/// nothing at all. This is that click.
///
/// WHAT MOVES. The dock slides straight down until its top edge reaches the
/// bottom of the screen, and everything in the band above it — the collapse
/// control, the Pro | Lite switch, the status pill, the keyboard hint — rides
/// the same distance, so the row stays together and lands just above the
/// bottom edge. One offset is added to positions that are otherwise left
/// exactly as the builder baked them, which is why this cannot drift out of
/// step with the builder.
///
/// WHAT RIDES ALONG is found by RULE, not from a list: any direct child of the
/// canvas whose bottom edge sits on the band baseline. A list would be a
/// second place to remember the band's membership, and the next control added
/// to the band would simply be left behind — visibly, and only in the
/// collapsed state, which is the kind of fault that survives a long time.
///
/// WHEN IT MOVES BY ITSELF. Picking a tool means the next click is in the
/// scene, and a dock that stays up covers the very floor you are about to
/// build on. So arming any placement tool — a part card, a guided tool, a
/// block, the module picker, a stamp — collapses the dock as soon as the
/// pointer leaves it. Not the instant you click the card: a control must not
/// vanish from under a cursor that is still over it. Putting the tool down
/// (Esc, or the armed card again) brings the dock back, but ONLY when it was
/// this class that collapsed it — a dock you closed yourself stays closed
/// until you open it. The chevron and the Tab key toggle it either way.
///
/// THE PILLS. A collapse you asked for hides the status and hint pills: you
/// wanted to look at the scene. An automatic one keeps them, because the
/// status pill is carrying the step guidance for the tool you just picked
/// ("Aim at open ground…"), and the whole point of moving the dock was to
/// let you use that tool.
/// </summary>
public class DockCollapse : MonoBehaviour
{
    [Tooltip("The dock. Assigned by the UI builder.")]
    public RectTransform dock;

    [Tooltip("The chevron; rotated to point the other way while collapsed.")]
    public RectTransform icon;

    [Tooltip("Collapse by itself when a placement tool is armed, and come back when it is put down.")]
    public bool autoCollapse = true;

    /// <summary>Seconds for the slide, in unscaled time.</summary>
    const float Duration = 0.22f;

    /// <summary>
    /// How close to the band baseline a canvas child has to sit to count as
    /// part of the band. Generous: the point is to catch anything a person
    /// placed in the row by eye, not to demand an exact number.
    /// </summary>
    const float BandTolerance = 8f;

    readonly List<RectTransform> _riders = new List<RectTransform>();
    readonly List<Vector2> _openPositions = new List<Vector2>();

    bool _collapsed;
    float _t;          // 0 = open, 1 = collapsed
    bool _animating;
    GameObject _statusPill, _hintPill;
    bool _statusWasActive, _hintWasActive;
    bool _pillsHidden;
    Canvas _canvas;

    // Automatic collapse. "Pending" is the moment between a card being
    // clicked and the pointer leaving the dock; "auto" records who collapsed
    // it, because only an automatic collapse is undone by putting the tool
    // down.
    bool _wasArmed;
    bool _pendingAuto;
    bool _autoCollapsed;

    /// <summary>Whether the dock is currently out of the way.</summary>
    public bool Collapsed => _collapsed;

    /// <summary>Whether the current collapse was this class's own doing.</summary>
    public bool AutoCollapsed => _collapsed && _autoCollapsed;

    /// <summary>
    /// How far everything is currently displaced from where the builder baked
    /// it: 0 when open, negative while collapsing or collapsed. Published so
    /// UIWiringCheck can test the band's layout in play mode without having to
    /// know whether the dock happens to be down at that moment, and so the
    /// popovers that dock above the band can follow it.
    /// </summary>
    public float Offset { get; private set; }

    void Awake()
    {
        _canvas = GetComponentInParent<Canvas>();
        CollectRiders();

        var button = GetComponent<Button>();
        if (button != null)
            button.onClick.AddListener(Toggle);
    }

    /// <summary>
    /// The dock, plus every band control. Positions are captured here so the
    /// open state is whatever the builder baked, never a number repeated in
    /// this file.
    /// </summary>
    void CollectRiders()
    {
        _riders.Clear();
        _openPositions.Clear();

        if (dock != null)
            Add(dock);

        if (_canvas == null)
            return;

        _statusPill = UIChrome.FindPanel(_canvas.transform, "StatusPill")?.gameObject;
        _hintPill = UIChrome.FindPanel(_canvas.transform, "HintPill")?.gameObject;

        foreach (Transform child in _canvas.transform)
        {
            if (!(child is RectTransform rt) || rt == dock)
                continue;

            // Bottom-anchored, sitting on the band baseline. Panels anchored
            // to the top or stretched over the whole canvas are not in the
            // band and must not move with it.
            if (!Mathf.Approximately(rt.anchorMin.y, 0f) || !Mathf.Approximately(rt.anchorMax.y, 0f))
                continue;
            if (Mathf.Abs(rt.anchoredPosition.y - UIChrome.BandY) > BandTolerance)
                continue;

            Add(rt);
        }

        void Add(RectTransform rt)
        {
            _riders.Add(rt);
            _openPositions.Add(rt.anchoredPosition);
        }
    }

    /// <summary>The chevron and the Tab key: a change the person asked for.</summary>
    public void Toggle() => SetCollapsed(!_collapsed);

    /// <summary>Collapse or open on request. A requested collapse hides the pills.</summary>
    public void SetCollapsed(bool collapsed) => SetCollapsed(collapsed, hidePills: collapsed, automatic: false);

    void SetCollapsed(bool collapsed, bool hidePills, bool automatic)
    {
        _pendingAuto = false;

        if (_collapsed == collapsed)
        {
            // Asking for the state it is already in only settles ownership: a
            // chevron press over an automatic collapse makes it a manual one,
            // so putting the tool down no longer reopens it.
            if (collapsed && !automatic)
                _autoCollapsed = false;
            return;
        }

        _collapsed = collapsed;
        _autoCollapsed = collapsed && automatic;
        _animating = true;

        if (collapsed)
        {
            if (hidePills)
            {
                SetPillVisibility(_statusPill, true, ref _statusWasActive);
                SetPillVisibility(_hintPill, true, ref _hintWasActive);
                _pillsHidden = true;
            }
        }
        else if (_pillsHidden)
        {
            SetPillVisibility(_statusPill, false, ref _statusWasActive);
            SetPillVisibility(_hintPill, false, ref _hintWasActive);
            _pillsHidden = false;
        }
    }

    static void SetPillVisibility(GameObject pill, bool collapsed, ref bool wasActive)
    {
        if (pill == null) return;
        if (collapsed)
        {
            wasActive = pill.activeSelf;
            pill.SetActive(false);
        }
        else pill.SetActive(wasActive);
    }

    void Update()
    {
        if (autoCollapse)
            FollowTools();

        // Tab toggles the dock — unless a text field has the keyboard. The
        // block rename field and the code box both live in this canvas, and
        // a Tab typed into either must not move the dock.
        if (Input.GetKeyDown(KeyCode.Tab) && !TextFieldHasFocus())
            Toggle();

        if (!_animating)
            return;

        float target = _collapsed ? 1f : 0f;
        // Unscaled: a paused or slowed timeScale must not leave the dock
        // stranded halfway down.
        _t = Mathf.MoveTowards(_t, target, Time.unscaledDeltaTime / Duration);
        if (Mathf.Approximately(_t, target))
            _animating = false;

        Apply();
    }

    /// <summary>
    /// Edge-triggered on the tools' state, never level-triggered: a dock the
    /// person opened while a tool stays armed must not be pushed straight
    /// back down every frame.
    /// </summary>
    void FollowTools()
    {
        bool armed = ActiveInteraction.IsArmed;

        if (armed && !_wasArmed)
        {
            // Just armed. If the dock is up, take it down once the pointer has
            // left it — the card that armed the tool is under the pointer now.
            if (!_collapsed)
                _pendingAuto = true;
        }
        else if (!armed && _wasArmed)
        {
            // Just put down. Only an automatic collapse comes back by itself.
            _pendingAuto = false;
            if (_collapsed && _autoCollapsed)
                SetCollapsed(false, hidePills: false, automatic: true);
        }
        _wasArmed = armed;

        if (_pendingAuto && !PointerOverDock())
            SetCollapsed(true, hidePills: false, automatic: true);
    }

    bool PointerOverDock()
    {
        if (dock == null)
            return false;

        Camera cam = _canvas != null && _canvas.renderMode != RenderMode.ScreenSpaceOverlay
            ? _canvas.worldCamera
            : null;
        return RectTransformUtility.RectangleContainsScreenPoint(dock, Input.mousePosition, cam);
    }

    static bool TextFieldHasFocus()
    {
        GameObject selected = EventSystem.current != null
            ? EventSystem.current.currentSelectedGameObject
            : null;
        return selected != null &&
               (selected.GetComponent<TMP_InputField>() != null ||
                selected.GetComponent<InputField>() != null);
    }

    void Apply()
    {
        // Smoothstep rather than linear: the slide decelerates into both ends,
        // which is what the rest of this UI's motion does (see UIActionStack).
        float eased = _t * _t * (3f - 2f * _t);
        Offset = -UIChrome.CollapseDrop * eased;

        for (int i = 0; i < _riders.Count; i++)
        {
            RectTransform rt = _riders[i];
            if (rt == null)
                continue;

            Vector2 open = _openPositions[i];
            rt.anchoredPosition = new Vector2(open.x, open.y + Offset);
        }

        if (icon != null)
            icon.localEulerAngles = new Vector3(0f, 0f, 180f * eased);
    }
}
