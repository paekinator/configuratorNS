using System;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Decor owns only its current gesture; commits use the existing workspace history.</summary>
[DefaultExecutionOrder(-80)]
public sealed class DecorController : MonoBehaviour
{
    public static DecorController Instance { get; private set; }
    public static event Action Changed;
    public DecorInstance Selected { get; private set; }
    public bool IsPlacing => _preview != null;
    public bool IsLoading => _preview != null && _preview.IsLoading;
    /// <summary>
    /// A press landed on a decor item and has not yet resolved into a click
    /// or a drag. Set before the order-0 controllers run their Update, so
    /// Space can leave the piece beneath that decor alone for the press.
    /// </summary>
    public bool HasPendingPick => _pendingPick != null;
    public string Status { get; private set; } = "Drag decor onto a suitable surface.";
    public static bool OwnsInput => Instance != null && (Instance.IsPlacing ||
        Instance._claimedFrame == Time.frameCount || LeftClickGesture.PressClaim == Instance);
    public float SnapMm = 10f;
    DecorInstance _preview, _moving;
    // A press on decor is only remembered: a clean release selects it, a drag
    // gives the gesture to the marquee (see TrackPendingPick).
    DecorInstance _pendingPick;
    Transform _support;
    Vector3 _normal = Vector3.up;
    bool _valid, _libraryDrag;
    float _yaw;
    int _startedFrame, _claimedFrame = -1;
    LineRenderer _outline;
    Material _outlineMaterial;
    BuildController _build;
    PieceInstanceFactory _factory;
    ConfigurationRestorer _restorer;
    ConfigurationCodeUI _codeUI;
    UIConfirmDialog _confirm;
    Camera Cam => _build != null && _build.cam != null ? _build.cam : Camera.main;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (FindFirstObjectByType<BuildController>() != null) Ensure();
    }

    public static DecorController Ensure()
    {
        if (Instance == null) Instance = FindFirstObjectByType<DecorController>();
        if (Instance == null) Instance = new GameObject("DecorTools").AddComponent<DecorController>();
        return Instance;
    }

    void Awake() { Instance = this; _build = FindFirstObjectByType<BuildController>(); }
    void OnEnable() => SpaceModeController.ModeChanged += ModeChanged;
    void ModeChanged(bool active) { CancelPlacement(); Select(null); _pendingPick = null; }
    void Start() => RefreshContext();
    void RefreshContext()
    {
        _factory = FindFirstObjectByType<PieceInstanceFactory>();
        _restorer = FindFirstObjectByType<ConfigurationRestorer>();
        _codeUI = FindFirstObjectByType<ConfigurationCodeUI>();
        _confirm = FindFirstObjectByType<UIConfirmDialog>();
    }
    void OnDisable()
    {
        SpaceModeController.ModeChanged -= ModeChanged;
        CancelPlacement(); Select(null); _pendingPick = null;
    }
    void OnDestroy()
    {
        if (Instance == this) Instance = null;
        if (_outlineMaterial != null) Destroy(_outlineMaterial);
    }
    public static void NotifyUI() { Changed?.Invoke(); }

    public void BeginPlacement(DecorAssetDefinition definition, bool dragging = false)
    {
        RefreshContext();
        _pendingPick = null;
        // Space is not a decor editor: furnishings arrive with each placed design.
        if (SpaceModeController.Active)
        { SetStatus("Decor comes with each placed design · add or edit decor in Design", always: true); return; }
        ActiveInteraction.Exit();
        if (definition == null || !definition.IsAvailable)
        { SetStatus("Asset required. This item needs a production model before it can be placed."); return; }
        MarqueeSelectionController.CancelPending();
        FindFirstObjectByType<SpaceInteractionController>()?.DeselectAll();
        DecorSurface.PrepareSpaceGeometry();
        Select(null);
        var record = new DecorRecord { InstanceId = Guid.NewGuid().ToString("N"), AssetId = definition.Id };
        _preview = DecorScene.Create(record);
        _preview.SetPreview(true);
        _libraryDrag = dragging;
        _startedFrame = Time.frameCount;
        _yaw = 0f;
        SetStatus("Loading " + definition.Name + "…");
    }

    public void EndLibraryDrag(Vector2 screenPosition)
    {
        if (!IsPlacing) return;
        _libraryDrag = false;
        if (PointerOverUI()) { CancelPlacement(); return; }
        UpdatePreview(screenPosition);
        // An async asset may finish after mouse-up. Keep it armed, never place invisibly.
        if (_valid) CommitPlacement();
        else SetStatus(IsLoading ? "Loading decor… then click a surface to place." : "Choose a suitable surface; click to place or Esc to cancel.");
    }

    public void CancelPlacement()
    {
        if (_preview != null)
        { _preview.gameObject.SetActive(false); Destroy(_preview.gameObject); _preview = null; }
        if (_moving != null && _moving.Visual != null) _moving.Visual.SetActive(true);
        _moving = null; _support = null; _valid = false; _libraryDrag = false;
        DrawOutline();
        NotifyUI();
    }

    public void Select(DecorInstance instance)
    {
        if (Selected == instance) return;
        Selected = instance;
        if (instance != null)
        {
            MarqueeSelectionController.CancelPending();
            FindFirstObjectByType<SpaceInteractionController>()?.DeselectAll();
            DockTabs dock = FindFirstObjectByType<DockTabs>();
            if (dock != null) dock.Show(DockTabs.Page.Decor);
            // In Space a selection is view-only: the item belongs to its placed design.
            SetStatus((instance.Definition != null ? instance.Definition.Name : instance.AssetId) +
                (SpaceModeController.Active ? " · part of the placed design · edit decor in Design" :
                instance.IsMissing ? " · Asset unavailable · saved placement retained" :
                " · M move · R rotate · Ctrl+D duplicate · Delete remove"));
        }
        NotifyUI();
        DrawOutline();
    }

    void Update()
    {
        if (Cam == null || (_build != null && BuildHistory.Instance != null && BuildHistory.Instance.IsRestoring)) return;
        if (StartScreenUI.IsOpen || (_factory != null && _factory.IsBuilding) || (_restorer != null && _restorer.IsRunning) ||
            (_codeUI != null && _codeUI.IsDialogOpen) || (_confirm != null && _confirm.card != null && _confirm.card.activeInHierarchy)) return;
        if (Typing()) return;
        if (Selected != null && !Selected.gameObject.activeInHierarchy) Select(null);
        if (Input.GetKeyDown(KeyCode.Escape)) { CancelPlacement(); Select(null); return; }
        if (IsPlacing)
        {
            if (Input.GetKeyDown(KeyCode.R)) _yaw += Input.GetKey(KeyCode.LeftShift) ? 15f : 90f;
            if (Input.GetMouseButtonDown(1)) { CancelPlacement(); return; }
            UpdatePreview(Input.mousePosition);
            if (!_libraryDrag && Time.frameCount > _startedFrame && LeftClickGesture.ClickReleased && !PointerOverUI())
            { LeftClickGesture.PressClaim = this; _claimedFrame = Time.frameCount; if (_valid) CommitPlacement(); }
            return;
        }
        if (ActiveInteraction.IsArmed) { if (Selected != null) Select(null); _pendingPick = null; return; }
        // Space is not a decor editor: no edit shortcuts there, selection stays view-only.
        if (Selected != null && !SpaceModeController.Active)
        {
            bool mod = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl) || Input.GetKey(KeyCode.LeftCommand) || Input.GetKey(KeyCode.RightCommand);
            if (Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) DeleteSelected();
            else if (mod && Input.GetKeyDown(KeyCode.D)) DuplicateSelected();
            else if (Input.GetKeyDown(KeyCode.M)) MoveSelected();
            else if (Input.GetKeyDown(KeyCode.R)) RotateSelected(Input.GetKey(KeyCode.LeftShift) ? 15f : 90f);
        }
        TrackPendingPick();
        DrawOutline();
    }

    /// <summary>
    /// Click acts, drag selects. A press on decor is only remembered; a clean
    /// release selects that item and claims the gesture — this controller runs
    /// before the marquee (execution order -80), so the marquee's click handler
    /// in the same frame sees the claim and stays out. Once the press travels
    /// into a drag the pick is dropped and the marquee draws its rectangle,
    /// starting on decor or not. M and the Move button still move an item.
    /// A press on nothing deselects at once, as before.
    /// </summary>
    void TrackPendingPick()
    {
        if (!Input.GetMouseButton(0) && !Input.GetMouseButtonUp(0)) _pendingPick = null;
        if (LeftClickGesture.PressedThisFrame && !LeftClickGesture.PressStartedOverUI && LeftClickGesture.PressClaim == null)
        {
            _pendingPick = TryPick(Input.mousePosition, out DecorInstance hit) ? hit : null;
            if (_pendingPick == null && Selected != null) Select(null);
        }
        if (_pendingPick == null) return;
        if (LeftClickGesture.IsDragging)
        {
            // The drag is the marquee's: a rectangle replaces the selection,
            // so the item picked by an earlier click does not linger.
            _pendingPick = null;
            if (Selected != null) Select(null);
            return;
        }
        if (LeftClickGesture.ClickReleased && LeftClickGesture.PressClaim == null)
        {
            DecorInstance picked = _pendingPick;
            _pendingPick = null;
            if (picked != null && picked.gameObject.activeInHierarchy)
            { LeftClickGesture.PressClaim = this; _claimedFrame = Time.frameCount; Select(picked); }
        }
    }

    void LateUpdate()
    {
        // Library drags finish in the EventSystem callback (EndLibraryDrag);
        // a press-drag on placed decor is the marquee's gesture now.
        DrawOutline();
    }

    public bool TryPick(Vector2 screen, out DecorInstance instance)
    {
        instance = null;
        if (Cam == null) return false;
        int mask = _build != null ? ~_build.ghostLayerMask.value : ~0;
        RaycastHit[] hits = Physics.RaycastAll(Cam.ScreenPointToRay(screen), 10000f, mask, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit hit in hits)
        {
            if (DecorSurface.IsHelper(hit.collider)) continue;
            instance = hit.collider.GetComponentInParent<DecorInstance>();
            return instance != null && !instance.IsPreview;
        }
        return false;
    }

    public bool UpdatePreview(Vector2 screen)
    {
        _valid = false;
        if (_preview == null || Cam == null) return false;
        if (_preview.IsMissing)
        {
            if (!_preview.IsLoading) SetStatus("The model is unavailable. Choose another item or press Esc.");
            return false;
        }
        if (PointerOverUI()) { DrawOutline(); return false; }
        int mask = _build != null ? ~_build.ghostLayerMask.value : ~0;
        RaycastHit[] hits = Physics.RaycastAll(Cam.ScreenPointToRay(screen), 10000f, mask, QueryTriggerInteraction.Ignore);
        Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
        foreach (RaycastHit hit in hits)
        {
            if (DecorSurface.IsHelper(hit.collider)) continue;
            DecorInstance hitDecor = hit.collider.GetComponentInParent<DecorInstance>();
            if (hitDecor == _preview || (_moving != null && hitDecor == _moving)) continue;
            bool ground = _build != null && (_build.floorMask.value & (1 << hit.collider.gameObject.layer)) != 0;
            bool horizontal = Vector3.Dot(hit.normal, Vector3.up) > 0.94f;
            bool wall = Mathf.Abs(Vector3.Dot(hit.normal, Vector3.up)) < 0.12f;
            DecorPlacement allowed = _preview.Definition.Placement;
            bool suitable = horizontal && ((ground && (allowed & DecorPlacement.Floor) != 0) ||
                (!ground && (allowed & DecorPlacement.Surface) != 0)) || wall && (allowed & DecorPlacement.Wall) != 0;
            if (!suitable) { SetStatus("This item needs " + _preview.Definition.Placement.ToString().ToLowerInvariant() + " placement."); break; }
            _normal = wall ? hit.normal : Vector3.up;
            _support = DecorSurface.AttachmentRoot(hit.collider);
            if (_moving != null && DecorSurface.WouldCycle(_moving, _support))
            { SetStatus("An item cannot be supported by one of its own attached items."); break; }
            Vector3 point = hit.point;
            Vector3 insertion = default;
            bool socket = horizontal && DecorPlacementSocket.TryFind(hit.collider, _preview.AssetId, out insertion);
            if (socket) point = insertion;
            if (!socket && !Input.GetKey(KeyCode.LeftShift) && !Input.GetKey(KeyCode.RightShift))
            {
                float step = NeospaceUnits.Mm(SnapMm);
                Vector3 right = wall ? Vector3.Cross(Vector3.up, hit.normal).normalized : Vector3.right;
                Vector3 forward = wall ? Vector3.up : Vector3.forward;
                point += right * (Mathf.Round(Vector3.Dot(point, right) / step) * step - Vector3.Dot(point, right));
                point += forward * (Mathf.Round(Vector3.Dot(point, forward) / step) * step - Vector3.Dot(point, forward));
            }
            _preview.transform.SetPositionAndRotation(point, wall ? Quaternion.LookRotation(hit.normal, Vector3.up) * Quaternion.AngleAxis(_yaw, Vector3.forward) : Quaternion.Euler(0, _yaw, 0));
            if (!socket) SeatOnPlane(_preview, hit.point, _normal);
            Physics.SyncTransforms();
            _valid = !Overlaps(_preview, hit.collider);
            SetStatus(_valid ? "Release or click to place · R rotate · Shift for precise placement · Esc cancel" : "Decor overlaps another object. Move it to a clear surface.");
            break;
        }
        DrawOutline();
        return _valid;
    }

    public static void SeatOnPlane(DecorInstance instance, Vector3 point, Vector3 normal)
    {
        float min = float.PositiveInfinity;
        foreach (Renderer renderer in instance.Visual.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled) continue;
            Bounds b = renderer.localBounds;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 corner = renderer.transform.TransformPoint(b.center + Vector3.Scale(b.extents, new Vector3(x, y, z)));
                min = Mathf.Min(min, Vector3.Dot(corner - point, normal));
            }
        }
        if (!float.IsInfinity(min)) instance.transform.position -= normal * min;
    }

    bool Overlaps(DecorInstance instance, Collider support)
    {
        if (!instance.TryBounds(out Bounds bounds)) return true;
        Vector3 extents = Vector3.Max(bounds.extents - Vector3.one * NeospaceUnits.Mm(1), Vector3.one * NeospaceUnits.Mm(0.1f));
        int mask = _build != null ? ~_build.ghostLayerMask.value : ~0;
        foreach (Collider collider in Physics.OverlapBox(bounds.center, extents, Quaternion.identity, mask, QueryTriggerInteraction.Ignore))
        {
            if (collider == support) continue;
            DecorInstance decor = collider.GetComponentInParent<DecorInstance>();
            if (decor == instance || (_moving != null && decor == _moving)) continue;
            if (_build != null && (_build.floorMask.value & (1 << collider.gameObject.layer)) != 0) continue;
            if (DecorSurface.IsHelper(collider)) continue;
            // Ignore slot helpers: the panel's own collision is authoritative.
            if (collider.GetComponentInParent<PanelSlotHandle>() != null && collider.GetComponentInParent<PanelInstance>() == null) continue;
            return true;
        }
        return false;
    }

    public bool CommitPlacement()
    {
        if (!_valid || _preview == null || _preview.IsMissing) return false;
        DecorInstance placed;
        if (_moving != null)
        {
            placed = _moving;
            placed.transform.SetPositionAndRotation(_preview.transform.position, _preview.transform.rotation);
            placed.transform.localScale = _preview.transform.localScale;
            if (placed.Visual != null) placed.Visual.SetActive(true);
            _preview.gameObject.SetActive(false); Destroy(_preview.gameObject);
        }
        else { placed = _preview; placed.SetPreview(false); }
        placed.AttachTo(_support, _normal);
        _preview = null; _moving = null; _valid = false; _libraryDrag = false;
        _claimedFrame = Time.frameCount;
        Physics.SyncTransforms();
        Select(placed);
        DecorScene.NotifyChanged();
        return true;
    }

    public void MoveSelected()
    {
        if (Selected == null || Selected.IsMissing || IsPlacing || SpaceModeController.Active) return;
        DecorInstance source = Selected;
        ActiveInteraction.Exit();
        DecorSurface.PrepareSpaceGeometry();
        _moving = source;
        _preview = DecorScene.Create(source.Capture());
        _preview.SetPreview(true);
        source.Visual.SetActive(false);
        _yaw = PlacementAngle(source);
        _startedFrame = Time.frameCount;
        SetStatus("Move to a surface · click to confirm · Esc restores the original position");
    }

    public void RotateSelected(float degrees)
    {
        if (Selected == null || IsPlacing || SpaceModeController.Active) return;
        DecorRecord before = Selected.Capture();
        Transform surface = DecorSurface.Resolve(before.ParentInstanceId, before.SurfaceId, Selected);
        Vector3 normal = Selected.SupportNormal;
        Vector3 contact = ContactPoint(Selected, normal);
        Selected.transform.Rotate(normal, degrees, Space.World);
        if (!Selected.IsMissing) SeatOnPlane(Selected, contact, normal);
        Selected.AttachTo(surface);
        Physics.SyncTransforms();
        DecorScene.NotifyChanged();
    }

    public void DuplicateSelected()
    {
        if (Selected == null || Selected.IsMissing || IsPlacing || SpaceModeController.Active) return;
        DecorInstance source = Selected;
        ActiveInteraction.Exit();
        DecorSurface.PrepareSpaceGeometry();
        DecorRecord record = source.Capture();
        record.InstanceId = Guid.NewGuid().ToString("N");
        record.ParentInstanceId = ""; record.SurfaceId = "";
        _preview = DecorScene.Create(record); _preview.SetPreview(true);
        _yaw = PlacementAngle(source);
        _startedFrame = Time.frameCount;
        SetStatus("Place the copy on a surface · Esc cancels");
    }

    public void DeleteSelected()
    {
        if (Selected == null || SpaceModeController.Active) return;
        CancelPlacement();
        DecorInstance removed = Selected;
        // Children stay at their last world pose when their support is removed.
        foreach (DecorInstance child in FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (child != removed && child.Record != null && child.Record.ParentInstanceId == removed.InstanceId)
                child.AttachTo(null);
        Select(null);
        removed.gameObject.SetActive(false); Destroy(removed.gameObject);
        DecorScene.NotifyChanged();
    }

    public void ResizeSelected(float multiplier)
    {
        if (Selected == null || Selected.Definition == null || !Selected.Definition.AllowResize || IsPlacing || multiplier <= 0f ||
            SpaceModeController.Active) return;
        DecorRecord record = Selected.Capture();
        Transform surface = DecorSurface.Resolve(record.ParentInstanceId, record.SurfaceId, Selected);
        Vector3 normal = Selected.SupportNormal;
        Vector3 contact = ContactPoint(Selected, normal);
        Vector3 oldScale = Selected.transform.localScale;
        multiplier = Mathf.Clamp(multiplier, .25f / Mathf.Min(oldScale.x, oldScale.y, oldScale.z),
            4f / Mathf.Max(oldScale.x, oldScale.y, oldScale.z));
        Selected.transform.localScale = oldScale * multiplier;
        if (!Selected.IsMissing) SeatOnPlane(Selected, contact, normal);
        Selected.AttachTo(surface);
        Physics.SyncTransforms();
        DecorScene.NotifyChanged();
    }

    public void SetVariant(string id)
    {
        if (Selected == null || Selected.Definition == null || IsPlacing || SpaceModeController.Active) return;
        bool known = string.IsNullOrEmpty(id);
        if (Selected.Definition.Variants != null)
            foreach (DecorMaterialVariant variant in Selected.Definition.Variants)
                if (variant != null && variant.Id == id) known = true;
        if (!known) return;
        Selected.Record.VariantId = id ?? "";
        Selected.ApplyAppearance();
        Physics.SyncTransforms();
        DecorScene.NotifyChanged();
    }

    public void SetTint(Color? tint)
    {
        if (Selected == null || Selected.Definition == null || !Selected.Definition.SupportsColor || IsPlacing ||
            SpaceModeController.Active) return;
        Selected.Record.HasTint = tint.HasValue;
        Color value = tint ?? Color.white;
        Selected.Record.TintR = value.r; Selected.Record.TintG = value.g;
        Selected.Record.TintB = value.b; Selected.Record.TintA = value.a;
        Selected.ApplyAppearance();
        DecorScene.NotifyChanged();
    }

    static Vector3 ContactPoint(DecorInstance instance, Vector3 normal)
    {
        Vector3 origin = instance.transform.position;
        if (instance.Visual == null) return origin;
        float min = float.PositiveInfinity;
        foreach (Renderer renderer in instance.Visual.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled) continue;
            Bounds b = renderer.localBounds;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
                min = Mathf.Min(min, Vector3.Dot(renderer.transform.TransformPoint(b.center +
                    Vector3.Scale(b.extents, new Vector3(x, y, z))) - origin, normal));
        }
        return float.IsInfinity(min) ? origin : origin + normal * min;
    }

    static float PlacementAngle(DecorInstance source)
    {
        Vector3 normal = source.SupportNormal;
        return Mathf.Abs(Vector3.Dot(normal, Vector3.up)) < .12f
            ? (Quaternion.Inverse(Quaternion.LookRotation(normal, Vector3.up)) * source.transform.rotation).eulerAngles.z
            : source.transform.eulerAngles.y;
    }

    void SetStatus(string text, bool always = false)
    {
        if (!always && Status == text) return;
        Status = text; SelectionStatus.Set(text, 5f); NotifyUI();
    }

    static bool PointerOverUI() => EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
    static bool Typing()
    {
        GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
        return selected != null && selected.activeInHierarchy &&
            (selected.GetComponentInParent<TMP_InputField>() != null || selected.GetComponentInParent<InputField>() != null);
    }

    void DrawOutline()
    {
        DecorInstance target = _preview != null ? _preview : Selected;
        if (target == null) { if (_outline != null) _outline.enabled = false; return; }
        if (_outline == null)
        {
            _outlineMaterial = CreateOutlineMaterial();
            _outline = CreateOutlineLine(transform, "Decor selection outline", _outlineMaterial);
        }
        DrawOutlineBox(_outline, target, _preview == null || _valid ? UIThemeController.AccentColor : UIThemeController.DangerColor);
    }

    /// <summary>The outline material (URP unlit, coloured through _BaseColor). The caller owns and destroys it.</summary>
    public static Material CreateOutlineMaterial()
    {
        // A serialized material keeps the shader and its opaque variant in player builds.
        Material template = Resources.Load<Material>("Decor/Outline");
        if (template == null)
            throw new InvalidOperationException("Decor outline material is missing: Resources/Decor/Outline.mat");
        return new Material(template);
    }

    /// <summary>A LineRenderer set up like the decor selection outline; the marquee pools these for its decor.</summary>
    public static LineRenderer CreateOutlineLine(Transform parent, string name, Material material)
    {
        var go = new GameObject(name); go.transform.SetParent(parent, false);
        var line = go.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.useWorldSpace = true; line.loop = false;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        return line;
    }

    /// <summary>
    /// Fit a wire box around the target's visible bounds in the given colour.
    /// The line is switched off (and false returned) when the target is gone,
    /// inactive or has nothing to outline.
    /// </summary>
    public static bool DrawOutlineBox(LineRenderer line, DecorInstance target, Color colour)
    {
        if (line == null) return false;
        if (target == null || !target.gameObject.activeInHierarchy || !target.TryBounds(out Bounds bounds))
        { line.enabled = false; return false; }
        line.enabled = true;
        if (line.sharedMaterial != null) line.sharedMaterial.SetColor("_BaseColor", colour);
        line.startWidth = line.endWidth = NeospaceUnits.Mm(1.5f);
        Vector3 a = bounds.min, b = bounds.max;
        Vector3[] c = { new Vector3(a.x,a.y,a.z), new Vector3(b.x,a.y,a.z), new Vector3(b.x,a.y,b.z), new Vector3(a.x,a.y,b.z),
            new Vector3(a.x,b.y,a.z), new Vector3(b.x,b.y,a.z), new Vector3(b.x,b.y,b.z), new Vector3(a.x,b.y,b.z) };
        int[] path = { 0,1,2,3,0,4,5,1,5,6,2,6,7,3,7,4 };
        line.positionCount = path.Length;
        for (int i = 0; i < path.Length; i++) line.SetPosition(i, c[path[i]]);
        return true;
    }
}
