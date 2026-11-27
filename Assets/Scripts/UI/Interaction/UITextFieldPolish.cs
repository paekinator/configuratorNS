using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Makes a text box look like somewhere you can type.
///
/// Every field in the app was a flat grey rounded rectangle, identical
/// whether idle, under the pointer or holding the keyboard, with TMP's
/// default one-unit caret. Nothing on screen said "this is live" until a
/// character appeared in it. This adds the three signals a text box is
/// expected to give:
///
///  - HOVER: a faint outline, so the box answers the pointer before a click.
///  - FOCUS: a clear ring in the highlight colour — the one colour this app
///    uses to mean "this is the thing you are on" (UIThemeController
///    .HighlightColor). It fades in rather than switching, and it is what
///    tells you WHICH of three size fields has the keyboard.
///  - CARET: twice as wide, at the standard blink rate, so the insertion
///    point is easy to find.
///
/// The ring is a UIShape child, not an Image and not a tint on the field's
/// own fill: owners repaint that fill on every theme change, and one of them
/// repaints every Image under its dialog.
///
/// Nothing here changes what a field DOES. Enter, Escape and Tab between
/// fields are handled by the owners and by UIInteractionLayer.
/// </summary>
[DisallowMultipleComponent]
public sealed class UITextFieldPolish : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
{
    /// <summary>How many fields have the pointer over their text, for the text cursor.</summary>
    public static int HoveredCount { get; private set; }

    const float FocusStroke = 2f;
    const float HoverStroke = 1.25f;

    TMP_InputField _input;
    Image _fill;
    UIShape _ring;
    bool _over, _overText;
    float _hover, _focus;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => HoveredCount = 0;

    void Awake()
    {
        _input = GetComponent<TMP_InputField>();
        _fill = GetComponent<Image>();
        if (_input == null)
        {
            enabled = false;
            return;
        }

        // The caret's drawn width is this times a twentieth of the line
        // height: 1 is under a pixel at body size. The colour is left alone —
        // an owner that has not chosen one gets the text colour, which is
        // right on light and dark fields alike.
        if (_input.caretWidth < 2)
            _input.caretWidth = 2;
        _input.caretBlinkRate = 1.05f;

        // Under the text, over the fill. Built lazily so a field that is
        // never shown costs nothing.
    }

    void OnEnable()
    {
        _hover = _focus = 0f;
        Paint();
    }

    void OnDisable()
    {
        // No pointer-exit arrives for a field that is switched off under the
        // pointer, and a count left high would leave the text cursor on.
        _over = false;
        SetOverText(false);
        _hover = _focus = 0f;
        Paint();
    }

    public void OnPointerEnter(PointerEventData eventData) => _over = true;

    public void OnPointerExit(PointerEventData eventData) => _over = false;

    /// <summary>
    /// Whether the pointer is over the TEXT, not merely over the field. A
    /// composer holds buttons inside its box, and pointer-enter reaches the
    /// box when the pointer is over one of them; the text cursor belongs
    /// only where a click would place the caret.
    /// </summary>
    void TrackTextHover()
    {
        bool overText = false;
        if (_over && Decorated)
        {
            RectTransform area = _input.textViewport != null ? _input.textViewport : (RectTransform)transform;
            Canvas canvas = _fill != null ? _fill.canvas : null;
            Camera cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay
                ? canvas.worldCamera
                : null;
            overText = RectTransformUtility.RectangleContainsScreenPoint(area, Input.mousePosition, cam);
        }
        SetOverText(overText);
    }

    void SetOverText(bool overText)
    {
        if (_overText == overText)
            return;
        _overText = overText;
        HoveredCount = Mathf.Max(0, HoveredCount + (overText ? 1 : -1));
    }

    /// <summary>
    /// A long read-only text (the guide, the parts list) is a page to read,
    /// not a box to type in; a ring round it would promise the wrong thing.
    /// </summary>
    bool Decorated => _input != null && _input.interactable && !(_input.readOnly && _input.multiLine);

    void Update()
    {
        if (_input == null)
            return;

        TrackTextHover();

        bool decorated = Decorated;
        float hoverGoal = decorated && _over ? 1f : 0f;
        float focusGoal = decorated && _input.isFocused ? 1f : 0f;

        if (Mathf.Approximately(_hover, hoverGoal) && Mathf.Approximately(_focus, focusGoal))
            return;

        float dt = UIMotion.DeltaTime;
        _hover = Settle(UIMotion.Approach(_hover, hoverGoal, 22f, dt), hoverGoal);
        _focus = Settle(UIMotion.Approach(_focus, focusGoal, 26f, dt), focusGoal);
        Paint();
    }

    static float Settle(float value, float goal) => Mathf.Abs(value - goal) < 0.01f ? goal : value;

    void Paint()
    {
        float visible = Mathf.Max(_hover * 0.5f, _focus);
        if (visible <= 0.001f)
        {
            if (_ring != null && _ring.enabled)
                _ring.enabled = false;
            return;
        }

        if (_ring == null)
        {
            float radius = UIMotion.CornerRadius(_fill, 8f);
            _ring = UIShape.Create(transform, "FocusRing", radius, HoverStroke, Color.clear);
            // Straight after the field's own fill: under the text and caret.
            _ring.transform.SetAsFirstSibling();
        }
        if (!_ring.enabled)
            _ring.enabled = true;

        // Idle outline in the field's own contrast colour; the highlight
        // colour takes over as focus arrives.
        bool darkField = _fill != null && _fill.color.a > 0.05f && UIMotion.Luminance(_fill.color) < 0.42f;
        Color idle = darkField ? Color.white : UIThemeController.InkColor;
        idle.a = 0.34f * _hover;

        Color focused = UIThemeController.HighlightColor;
        focused.a = 0.95f;

        _ring.color = Color.Lerp(idle, focused, _focus);
        _ring.Stroke = Mathf.Lerp(HoverStroke, FocusStroke, _focus);
    }
}
