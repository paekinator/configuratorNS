using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// The interaction layer: one runtime host that gives every control in the
/// configurator the same feedback, wherever the control came from.
///
/// The interface is built in three places — baked into the scene by
/// ConfiguratorUIBuilder, stamped out from baked templates at runtime, and
/// constructed from code by a dozen self-contained panels. Feedback written
/// into any one of those would reach a third of the buttons. So nothing here
/// is baked and nothing asks a panel to opt in: this host watches for
/// controls as they appear and dresses them.
///
///   buttons        UIPressFeedback   visible hover and press tint, a press dip
///   text fields    UITextFieldPolish hover outline, focus ring, a caret you can see
///   panels         UIAppear          fade and settle in, out of their own pivot
///   shadows        UISoftShadow      behind the panel, replacing the baked child
///   Tab            moves between the text fields of the dialog you are in
///   pointer        a text cursor over anything you can type in (desktop)
///
/// It changes how things LOOK AND FEEL only. No button is rewired, no panel
/// is reparented, nothing is added to the canvas root (the modals must stay
/// its last children), and switching this component off returns the app to
/// exactly what the builder baked.
///
/// Created after scene load like the other bootstraps, and safe to create
/// again: the UI regression reloads the scene and replays every bootstrap.
/// </summary>
[DefaultExecutionOrder(28000)]
public sealed class UIInteractionLayer : MonoBehaviour
{
    static UIInteractionLayer _instance;

    Canvas _canvas;
    Transform _dockBody;

    Selectable[] _selectables = new Selectable[256];
    readonly HashSet<EntityId> _seenSelectables = new HashSet<EntityId>();
    readonly HashSet<EntityId> _seenTransforms = new HashSet<EntityId>();
    readonly List<Transform> _hosts = new List<Transform>();
    readonly List<TMP_InputField> _fields = new List<TMP_InputField>();

    Texture2D _textCursor;
    bool _textCursorShown;
    bool _textCursorMissing;

    // ------------------------------------------------------------------
    // What arrives how
    // ------------------------------------------------------------------

    /// <summary>
    /// Panels that open over the scene: they fade in and settle. Matched by
    /// name, as direct children of the canvas or of one of the hosts below.
    /// </summary>
    static readonly HashSet<string> Panels = new HashSet<string>
    {
        "ProjectsPanel", "ControlSettingsPanel", "BuildKitPanel",
        "AIDesignPanel", "LoadCodeDialog", "ShareCodeDialog", "WorkflowReview",
        "StartCard", "SpaceSizeDialog", "PalettePanel", "ColoursPanel", "Card",
    };

    /// <summary>
    /// Things that fade in and never change size: the dimming layer behind a
    /// dialog, and the hint that follows the pointer.
    /// </summary>
    static readonly HashSet<string> Backdrops = new HashSet<string>
    {
        "Backdrop", "DialogBackdrop", "ReviewBackdrop", "CursorTooltip",
    };

    /// <summary>
    /// Stretched, empty objects under the canvas that exist to hold a dialog
    /// and its backdrop. Their children are watched like the canvas's own.
    /// </summary>
    static readonly HashSet<string> Hosts = new HashSet<string>
    {
        "StartScreen", "SpacePlanningUI", "FinishPaletteUI", "PartColorPopover",
        "ConfirmDialog", "AddBlockDialog",
    };

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => _instance = null;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (_instance != null)
            return;
        // No canvas, no interface: the validation suite starts from an empty
        // scene and replays this once the real one is loaded.
        if (FindFirstObjectByType<Canvas>() == null)
            return;
        _instance = new GameObject("UIInteractionLayer").AddComponent<UIInteractionLayer>();
    }

    void OnDestroy()
    {
        ShowTextCursor(false);
        if (_instance == this)
            _instance = null;
    }

    void Start()
    {
        // The same lookup every other runtime panel uses, so this dresses the
        // canvas they build into. A dropdown opens a nested canvas of its own;
        // the root is the one that holds the interface.
        Canvas found = FindFirstObjectByType<Canvas>();
        _canvas = found != null ? found.rootCanvas : null;
        if (_canvas == null)
        {
            enabled = false;
            return;
        }

        _dockBody = UIChrome.FindPanel(_canvas.transform, UIChrome.DockBodyPath);
        ReplaceBakedShadows();
        Watch();
    }

    void Update()
    {
        if (_canvas == null)
            return;

        if (Input.GetKeyDown(KeyCode.Tab))
            TabBetweenFields(Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift));

        ShowTextCursor(UITextFieldPolish.HoveredCount > 0 && Cursor.lockState != CursorLockMode.Locked);
    }

    /// <summary>
    /// Late, so a panel built and opened by a click this frame is dressed
    /// BEFORE it is first drawn — otherwise it would show for one frame at
    /// full size and then start its arrival.
    /// </summary>
    void LateUpdate()
    {
        if (_canvas != null)
            Watch();
    }

    void Watch()
    {
        WatchSelectables();
        WatchPanels();
    }

    // ------------------------------------------------------------------
    // Buttons and text fields
    // ------------------------------------------------------------------

    void WatchSelectables()
    {
        int count = Selectable.allSelectableCount;
        if (count > _selectables.Length)
            _selectables = new Selectable[Mathf.NextPowerOfTwo(count)];
        count = Selectable.AllSelectablesNoAlloc(_selectables);

        // Ids of destroyed controls are never reused in a session, so this
        // only grows; emptying it now and then costs one cheap re-check each.
        if (_seenSelectables.Count > 8192)
            _seenSelectables.Clear();

        for (int i = 0; i < count; i++)
        {
            Selectable selectable = _selectables[i];
            _selectables[i] = null;
            if (selectable == null || !_seenSelectables.Add(selectable.GetEntityId()))
                continue;

            if (selectable is Button button)
                Dress(button);
            else if (selectable is TMP_InputField field)
                Dress(field);
        }
    }

    void Dress(Button button)
    {
        if (!(button.transform is RectTransform rt) || button.TryGetComponent(out UIPressFeedback _))
            return;
        if (!button.transform.IsChildOf(_canvas.transform))
            return;

        // A button stretched over its parent is a click-catcher — a dialog's
        // backdrop — not a control. Tinting it would brighten the whole
        // dimmed screen under the pointer.
        if (rt.anchorMin == Vector2.zero && rt.anchorMax == Vector2.one)
            return;

        Transform parent = rt.parent;
        if (parent != null)
        {
            // These draw their own state: the dock's tab blocks join the
            // body beneath them, and the workspace switch slides a capsule
            // under two labels. Shrinking a segment would open a gap.
            if (parent.GetComponent<DockTabs>() != null || parent.GetComponent<UIModeSwitchMotion>() != null)
                return;
        }

        var feedback = button.gameObject.AddComponent<UIPressFeedback>();

        // UIActionStack scales its buttons itself as they unfold; two owners
        // of one scale is a fight. They keep the tint.
        var stack = button.GetComponentInParent<UIActionStack>(true);
        feedback.pressedScale = stack != null && stack.items.Contains(rt) ? 1f : UIPressFeedback.ScaleFor(rt);
    }

    static void Dress(TMP_InputField field)
    {
        if (!field.TryGetComponent(out UITextFieldPolish _))
            field.gameObject.AddComponent<UITextFieldPolish>();
    }

    // ------------------------------------------------------------------
    // Panels
    // ------------------------------------------------------------------

    void WatchPanels()
    {
        if (_seenTransforms.Count > 4096)
        {
            _seenTransforms.Clear();
            _hosts.Clear();
        }

        Transform root = _canvas.transform;
        for (int i = 0; i < root.childCount; i++)
        {
            Transform child = root.GetChild(i);
            if (!_seenTransforms.Add(child.GetEntityId()))
                continue;

            string name = child.name;
            if (Hosts.Contains(name))
                _hosts.Add(child);
            else
                Arrive(child, name);
        }

        for (int h = _hosts.Count - 1; h >= 0; h--)
        {
            Transform host = _hosts[h];
            if (host == null)
            {
                _hosts.RemoveAt(h);
                continue;
            }

            for (int i = 0; i < host.childCount; i++)
            {
                Transform child = host.GetChild(i);
                if (_seenTransforms.Add(child.GetEntityId()))
                    Arrive(child, child.name);
            }
        }

        // The dock's pages cross-fade as the tabs switch. Fade only: a page
        // fills the body, and the wiring check measures it against the body.
        if (_dockBody != null)
        {
            for (int i = 0; i < _dockBody.childCount; i++)
            {
                Transform page = _dockBody.GetChild(i);
                if (_seenTransforms.Add(page.GetEntityId()))
                    UIAppear.Attach(page.gameObject, 1f, 0.14f);
            }
        }
    }

    static void Arrive(Transform target, string name)
    {
        if (Panels.Contains(name))
            UIAppear.Attach(target.gameObject);
        else if (Backdrops.Contains(name))
            UIAppear.Attach(target.gameObject, 1f, name == "CursorTooltip" ? 0.12f : 0.16f);
    }

    // ------------------------------------------------------------------
    // Shadows
    // ------------------------------------------------------------------

    /// <summary>
    /// The builder bakes each panel's shadow as a child Image, which draws
    /// over the panel's own fill (see UISoftShadow). The child stays — the
    /// wiring check measures it and a layout group is told to ignore it —
    /// but its Image is switched off and the panel casts the shadow itself.
    /// Templates are included, so everything cloned from one inherits it.
    /// </summary>
    void ReplaceBakedShadows()
    {
        foreach (Image image in _canvas.GetComponentsInChildren<Image>(true))
        {
            if (image.name != "Shadow" || image.sprite == null || !image.enabled)
                continue;
            if (!(image.transform is RectTransform shadowRt) || !(shadowRt.parent is RectTransform panel))
                continue;

            var fill = panel.GetComponent<Graphic>();
            if (fill == null || fill.color.a < 0.95f)
                continue;   // a see-through panel would show the shadow through itself

            // The builder's spread is 28 units below a full-size panel and
            // scaled down for pills; read the scale back from the bake.
            float scale = Mathf.Clamp(Mathf.Abs(shadowRt.offsetMin.y) / 28f, 0.2f, 1.5f);
            if (UISoftShadow.Attach(panel.gameObject, scale) != null)
                image.enabled = false;
        }
    }

    // ------------------------------------------------------------------
    // Tab between fields
    // ------------------------------------------------------------------

    /// <summary>
    /// Tab moves to the next text field of the dialog the keyboard is in;
    /// Shift+Tab to the previous. Reading order: top to bottom, then left to
    /// right. With one field, or none focused, Tab is left to DockCollapse.
    /// </summary>
    void TabBetweenFields(bool backwards)
    {
        EventSystem events = EventSystem.current;
        GameObject selected = events != null ? events.currentSelectedGameObject : null;
        if (selected == null || !selected.TryGetComponent(out TMP_InputField current))
            return;
        if (!current.isFocused || current.multiLine)
            return;

        // The dialog: the ancestor sitting directly on the canvas.
        Transform group = current.transform;
        while (group.parent != null && group.parent != _canvas.transform)
            group = group.parent;
        if (group.parent == null)
            return;

        _fields.Clear();
        foreach (TMP_InputField field in group.GetComponentsInChildren<TMP_InputField>(false))
            if (field.isActiveAndEnabled && field.interactable && !field.readOnly)
                _fields.Add(field);
        if (_fields.Count < 2)
            return;

        _fields.Sort(ReadingOrder);
        int index = _fields.IndexOf(current);
        if (index < 0)
            return;

        TMP_InputField next = _fields[(index + (backwards ? -1 : 1) + _fields.Count) % _fields.Count];
        _fields.Clear();
        events.SetSelectedGameObject(next.gameObject);
        next.ActivateInputField();
    }

    static int ReadingOrder(TMP_InputField a, TMP_InputField b)
    {
        // Rows are bucketed rather than compared with a tolerance: a
        // tolerance is not transitive, and List.Sort is entitled to throw on
        // a comparison that contradicts itself.
        int rowA = Row(a), rowB = Row(b);
        if (rowA != rowB)
            return rowB.CompareTo(rowA);
        return a.transform.position.x.CompareTo(b.transform.position.x);
    }

    static int Row(TMP_InputField field)
    {
        float unit = Mathf.Max(0.0001f, field.transform.lossyScale.y) * 16f;
        return Mathf.RoundToInt(field.transform.position.y / unit);
    }

    // ------------------------------------------------------------------
    // Text cursor
    // ------------------------------------------------------------------

    /// <summary>
    /// The I-beam over a text field. On the web the browser's own cursor
    /// does this (CursorStyleController); on desktop the OS cursors cannot be
    /// reached, so the beam is a small texture of its own:
    /// Resources/UI/TextCursor, imported as a Cursor so it can be a hardware
    /// cursor. If it is missing the pointer is simply left as it is.
    /// </summary>
    void ShowTextCursor(bool show)
    {
#if UNITY_WEBGL && !UNITY_EDITOR
        return;
#else
        if (show == _textCursorShown || Application.isBatchMode)
            return;

        if (!show)
        {
            _textCursorShown = false;
            Cursor.SetCursor(null, Vector2.zero, CursorMode.Auto);
            return;
        }

        if (_textCursor == null && !_textCursorMissing)
        {
            _textCursor = Resources.Load<Texture2D>("UI/TextCursor");
            _textCursorMissing = _textCursor == null;
        }
        if (_textCursor == null)
            return;

        _textCursorShown = true;
        Cursor.SetCursor(_textCursor, new Vector2(_textCursor.width * 0.5f, _textCursor.height * 0.5f), CursorMode.Auto);
#endif
    }
}
