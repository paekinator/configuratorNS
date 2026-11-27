using System;
using UnityEngine;

/// <summary>
/// Makes a panel ARRIVE instead of switching on: it fades in and settles the
/// last few percent of its size, growing out of its own pivot. The panels
/// here are anchored at the control that opens them (the projects panel at
/// the project name, the Build Kit at the price), so growing from the pivot
/// reads as "this came out of that button" with no per-panel setup.
///
/// It plays every time the object is enabled. Nothing has to call it: every
/// panel in the app is opened with SetActive(true), and that is the trigger.
///
/// CLOSING stays instant unless the owner asks for <see cref="Dismiss"/>.
/// That is deliberate: a dozen scripts and the UI regressions read
/// activeSelf straight after closing a panel ("the Build Kit's close button
/// must close it", "closing the guide must restore input"), and a panel that
/// lingered for a fade would be reported open. Dismiss is for the few panels
/// whose owner tracks its own open state.
///
/// TWO THINGS IT DOES NOT OWN, and how it stays out of their way:
///
///  - Scale. StartScreenUI and SpacePlanningUI set their card's localScale
///    every frame to fit small windows. So this never stores a "real" scale
///    of its own: each frame it takes whatever scale it finds as the base —
///    unless that is exactly what it wrote last frame — and multiplies its
///    factor on top. Whoever else is driving the scale keeps driving it.
///  - Opacity. It adds a CanvasGroup rather than touching Image colours,
///    because several checks read an Image's alpha to decide whether it is
///    an invisible thing swallowing clicks.
/// </summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(30000)]
public sealed class UIAppear : MonoBehaviour
{
    [Tooltip("Seconds for the arrival.")]
    public float duration = UIMotion.Standard;

    [Tooltip("Scale the panel starts from. 1 fades only, with no change of size.")]
    public float fromScale = 0.965f;

    [Tooltip("Arrive once and then remove this component. For something that is added, " +
             "not opened — a chat bubble — which must not arrive again each time its panel is shown.")]
    public bool once;

    RectTransform _rt;
    CanvasGroup _group;
    float _t = 1f;             // 0 just enabled, 1 settled
    bool _leaving;
    bool _blockedRaycasts = true;
    Action _afterLeaving;
    Vector3 _baseScale = Vector3.one;
    Vector3 _writtenScale;
    bool _wroteScale;

    /// <summary>True while a <see cref="Dismiss"/> is fading the panel out.</summary>
    public bool Leaving => _leaving;

    /// <summary>Add (or reuse) the behaviour on <paramref name="panel"/>.</summary>
    public static UIAppear Attach(GameObject panel, float fromScale = 0.965f, float duration = UIMotion.Standard)
    {
        if (panel == null)
            return null;
        if (!panel.TryGetComponent(out UIAppear appear))
        {
            // AddComponent on a live panel runs OnEnable at once, with the
            // defaults. Undo that provisional start before the real settings
            // go in, or a fade-only panel is left a few percent small.
            appear = panel.AddComponent<UIAppear>();
            appear.Settle();
            appear.fromScale = fromScale;
            appear.duration = duration;
            // Added to a panel that is already on screen this frame: it was
            // just opened, so this is its arrival.
            if (panel.activeInHierarchy)
                appear.Play();
        }
        return appear;
    }

    /// <summary>
    /// Open <paramref name="panel"/>. The same as SetActive(true), except
    /// that a panel caught half-way through a <see cref="Dismiss"/> turns
    /// round and comes back instead of finishing its exit.
    /// </summary>
    public static void Show(GameObject panel)
    {
        if (panel == null)
            return;
        if (!panel.activeSelf)
            panel.SetActive(true);
        else if (panel.TryGetComponent(out UIAppear appear) && appear._leaving)
            appear.Play();
    }

    /// <summary>
    /// Close <paramref name="panel"/> with its exit if it has one, at once if
    /// it does not. <paramref name="then"/> runs when it is off.
    /// </summary>
    public static void Hide(GameObject panel, Action then = null)
    {
        if (panel == null)
            return;
        if (panel.TryGetComponent(out UIAppear appear))
        {
            appear.Dismiss(then);
            return;
        }
        panel.SetActive(false);
        then?.Invoke();
    }

    void Awake()
    {
        _rt = transform as RectTransform;
        if (!TryGetComponent(out _group))
            _group = gameObject.AddComponent<CanvasGroup>();
    }

    void OnEnable() => Play();

    void OnDisable()
    {
        // Switched off part-way: leave it whole, so the next thing to read
        // its scale or show it without this component sees a finished panel.
        bool wasLeaving = _leaving;
        bool arrived = _t >= 1f;
        Settle();
        if (wasLeaving)
        {
            Action after = _afterLeaving;
            _afterLeaving = null;
            after?.Invoke();
        }

        // Hidden before it finished arriving: it has still had its one go.
        if (once && !arrived)
            Destroy(this);
    }

    public void Play()
    {
        if (_rt == null)
            return;

        if (_leaving)
        {
            // Reopened mid-exit: come back from wherever it had got to.
            _leaving = false;
            _afterLeaving = null;
            if (_group != null)
                _group.blocksRaycasts = _blockedRaycasts;
        }
        else
        {
            _t = duration <= 0.001f ? 1f : 0f;
        }
        Apply();
    }

    /// <summary>
    /// Fade the panel out, then switch it off. <paramref name="then"/> runs
    /// once it is off. Safe to call on a panel that is already closed.
    /// </summary>
    public void Dismiss(Action then = null)
    {
        if (!gameObject.activeInHierarchy || !isActiveAndEnabled)
        {
            gameObject.SetActive(false);
            then?.Invoke();
            return;
        }

        _afterLeaving = then;
        if (_leaving)
            return;
        _leaving = true;
        _t = Mathf.Clamp01(_t);

        // A panel on its way out must not take a click meant for what is
        // behind it.
        if (_group != null)
        {
            _blockedRaycasts = _group.blocksRaycasts;
            _group.blocksRaycasts = false;
        }
    }

    void LateUpdate()
    {
        if (_leaving)
        {
            _t -= UIMotion.DeltaTime / Mathf.Max(0.01f, UIMotion.Exit);
            if (_t <= 0f)
            {
                // OnDisable settles the panel and runs the callback.
                gameObject.SetActive(false);
                return;
            }
            Apply();
            return;
        }

        if (_t >= 1f)
            return;

        _t += UIMotion.DeltaTime / Mathf.Max(0.01f, duration);
        if (_t < 1f)
        {
            Apply();
            return;
        }

        Settle();
        if (once)
            Destroy(this);
    }

    void Apply()
    {
        float eased = UIMotion.EaseOut(_t);

        // Opacity leads: the panel is readable before it has finished moving.
        if (_group != null)
            _group.alpha = Mathf.Clamp01(UIMotion.EaseOut(_t * 1.5f));

        if (_rt == null || Mathf.Approximately(fromScale, 1f))
            return;

        // Anything other than what was written last frame is somebody else's
        // scale, and therefore the one to build on.
        if (!_wroteScale || _rt.localScale != _writtenScale)
            _baseScale = _rt.localScale;

        float factor = Mathf.Lerp(fromScale, 1f, eased);
        _writtenScale = _baseScale * factor;
        _rt.localScale = _writtenScale;
        _wroteScale = true;
    }

    void Settle()
    {
        _t = 1f;
        if (_leaving && _group != null)
            _group.blocksRaycasts = _blockedRaycasts;
        _leaving = false;
        if (_group != null)
            _group.alpha = 1f;

        if (_rt != null && _wroteScale && _rt.localScale == _writtenScale)
            _rt.localScale = _baseScale;
        _wroteScale = false;
    }
}
