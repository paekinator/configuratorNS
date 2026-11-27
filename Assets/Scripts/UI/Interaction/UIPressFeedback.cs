using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// Makes a button feel pressed: it dips a few percent while the pointer is
/// down on it and comes back when released, and its hover and pressed tints
/// are strong enough to actually see.
///
/// The app's buttons all had a hover — a tint to 96% of their colour — and on
/// a #E2E2E2 surface that is four levels out of 255. On the dark buttons a
/// multiply cannot lighten anything at all, so "Generate", "Save project"
/// and "Request a quote" did not respond to the pointer in any visible way.
/// The interface was not static because it lacked animation; it was static
/// because it did not acknowledge the pointer.
///
/// TINT. For a Selectable using ColorTint this only retunes its ColorBlock —
/// the transition is still uGUI's own, so the disabled state, the fade and
/// every script that reads or sets colours keep working. A light surface is
/// darkened; a dark one cannot be lightened by a multiply, so it is let
/// through a little instead (alpha), which over the light chrome reads as
/// lifting. Which of the two a button is gets re-read whenever its fill
/// changes, because several buttons swap between the accent and the surface
/// colour as they are selected.
///
/// PRESS. A scale, about the button's CENTRE. Almost every button here is
/// placed with its pivot on a corner, so a plain localScale would shrink it
/// towards that corner; the position is nudged by the difference. Neither
/// the position nor the scale is owned by this component: each frame it
/// builds on whatever it finds, unless that is exactly what it wrote last
/// frame (the same rule as UIAppear), so a layout group, DockCollapse or a
/// drag can keep moving the button underneath it.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(29000)]
public sealed class UIPressFeedback : MonoBehaviour,
    IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
{
    [Tooltip("Scale while pressed. 1 leaves the size alone.")]
    public float pressedScale = 0.965f;

    [Tooltip("Retune the ColorBlock of a ColorTint selectable for visible hover and press.")]
    public bool tuneTint = true;

    Selectable _selectable;
    RectTransform _rt;

    bool _down;
    bool _over;
    float _factor = 1f;

    Vector2 _basePosition, _writtenPosition;
    Vector3 _baseScale = Vector3.one, _writtenScale;
    bool _wrote;

    bool _tuned;
    bool _tunedDark;
    Color _tunedFill;

    /// <summary>Press depth by size: a small control dips further than a wide card.</summary>
    public static float ScaleFor(RectTransform rt)
    {
        Vector2 size = rt.rect.size;
        float longest = Mathf.Max(size.x, size.y);
        if (longest >= 320f) return 0.985f;
        if (longest >= 160f) return 0.975f;
        return 0.955f;
    }

    void Awake()
    {
        _selectable = GetComponent<Selectable>();
        _rt = transform as RectTransform;
    }

    void OnEnable()
    {
        _down = _over = false;
        _factor = 1f;
        _wrote = false;
        TuneTint();
    }

    void OnDisable()
    {
        // Never leave a button part-pressed: a card cloned mid-press (the
        // drag ghost is an Instantiate of the card) would stay small.
        Restore();
        _down = _over = false;
        _factor = 1f;
    }

    public void OnPointerEnter(PointerEventData eventData)
    {
        _over = true;
        TuneTint();
    }

    public void OnPointerExit(PointerEventData eventData) => _over = false;

    public void OnPointerDown(PointerEventData eventData)
    {
        if (eventData.button != PointerEventData.InputButton.Left)
            return;
        if (_selectable != null && !_selectable.IsInteractable())
            return;
        _down = true;
        _over = true;
    }

    public void OnPointerUp(PointerEventData eventData) => _down = false;

    void LateUpdate()
    {
        // A click often changes the fill under the pointer (a chip becoming
        // the selected one), and the tint has to follow it.
        if (_over)
            TuneTint();

        bool interactable = _selectable == null || _selectable.IsInteractable();
        float target = _down && _over && interactable ? pressedScale : 1f;

        if (Mathf.Approximately(_factor, target))
        {
            if (!_down && _wrote && Mathf.Approximately(target, 1f))
                Restore();
            return;
        }

        // Down is quick, so the press lands with the click; up is a touch
        // slower, which is what makes it read as a spring.
        float rate = target < _factor ? 55f : 24f;
        _factor = UIMotion.Approach(_factor, target, rate, UIMotion.DeltaTime);
        if (Mathf.Abs(_factor - target) < 0.0015f)
            _factor = target;

        Apply();
    }

    void Apply()
    {
        if (_rt == null)
            return;

        if (!_wrote || _rt.anchoredPosition != _writtenPosition)
            _basePosition = _rt.anchoredPosition;
        if (!_wrote || _rt.localScale != _writtenScale)
            _baseScale = _rt.localScale;

        // Scaling about the pivot moves the centre by (centre - pivot) times
        // the change in scale; put that back.
        Vector2 size = _rt.rect.size;
        var toCentre = new Vector2((0.5f - _rt.pivot.x) * size.x * _baseScale.x,
                                   (0.5f - _rt.pivot.y) * size.y * _baseScale.y);

        _writtenScale = new Vector3(_baseScale.x * _factor, _baseScale.y * _factor, _baseScale.z);
        _writtenPosition = _basePosition + toCentre * (1f - _factor);

        _rt.localScale = _writtenScale;
        _rt.anchoredPosition = _writtenPosition;
        _wrote = true;
    }

    void Restore()
    {
        if (_rt != null && _wrote)
        {
            if (_rt.localScale == _writtenScale)
                _rt.localScale = _baseScale;
            if (_rt.anchoredPosition == _writtenPosition)
                _rt.anchoredPosition = _basePosition;
        }
        _wrote = false;
    }

    // ------------------------------------------------------------------
    // Tint
    // ------------------------------------------------------------------

    void TuneTint()
    {
        if (!tuneTint || _selectable == null ||
            _selectable.transition != Selectable.Transition.ColorTint ||
            _selectable.targetGraphic == null)
            return;

        Color fill = _selectable.targetGraphic.color;

        // A clear button (the icon buttons on a project row) has nothing to
        // tint; its icon carries it.
        if (fill.a < 0.05f)
            return;

        bool dark = UIMotion.Luminance(fill) < 0.42f;
        if (_tuned && dark == _tunedDark && fill == _tunedFill)
            return;

        ColorBlock colors = _selectable.colors;
        Color normal = colors.normalColor;

        if (dark)
        {
            // Small steps: the canvas blends in linear space, where letting
            // 7% of a white card through a near-black button already lifts
            // it from #3F to about #60. Much more and hover reads as disabled.
            colors.highlightedColor = new Color(normal.r, normal.g, normal.b, normal.a * 0.93f);
            colors.pressedColor = new Color(normal.r, normal.g, normal.b, normal.a * 0.86f);
        }
        else
        {
            colors.highlightedColor = new Color(normal.r * 0.925f, normal.g * 0.925f, normal.b * 0.925f, normal.a);
            colors.pressedColor = new Color(normal.r * 0.84f, normal.g * 0.84f, normal.b * 0.84f, normal.a);
        }

        // A clicked button stays "selected" until something else is clicked;
        // tinting that state leaves it looking hovered after the pointer has
        // gone.
        colors.selectedColor = normal;
        colors.fadeDuration = UIMotion.Quick;
        _selectable.colors = colors;

        _tuned = true;
        _tunedDark = dark;
        _tunedFill = fill;
    }
}
