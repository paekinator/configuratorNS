using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>An editable decor root. Missing art keeps its complete record, with no substitute geometry.</summary>
public sealed class DecorInstance : MonoBehaviour
{
    public DecorRecord Record { get; private set; }
    public string InstanceId => Record != null ? Record.InstanceId : null;
    public string AssetId => Record != null ? Record.AssetId : null;
    public DecorAssetDefinition Definition => DecorLibrary.Find(AssetId);
    public bool IsMissing => Visual == null;
    public bool IsLoading { get; private set; }
    public GameObject Visual { get; private set; }
    public bool IsPreview { get; set; }
    /// <summary>
    /// Space's "Decor off" view state: renderers and colliders are switched
    /// off while the object, its record and its attachment stay exactly as
    /// they are, so captures, codes and history still include it. Previews
    /// are never hidden by this flag.
    /// </summary>
    public bool Hidden { get; private set; }
    public Vector3 SupportNormal
    {
        get
        {
            if (Record == null) return Vector3.up;
            Vector3 normal = new Vector3(Record.SurfaceNormalX, Record.SurfaceNormalY, Record.SurfaceNormalZ);
            return _surface != null ? _surface.rotation * normal : normal;
        }
    }
    Transform _surface;
    int _loadVersion;
    Vector3 _loadedPosition, _loadedScale;
    Quaternion _loadedRotation;
    readonly Dictionary<Renderer, Material[]> _baseMaterials = new Dictionary<Renderer, Material[]>();
    readonly Dictionary<Renderer, bool> _baseRenderers = new Dictionary<Renderer, bool>();
    readonly Dictionary<Collider, bool> _baseColliders = new Dictionary<Collider, bool>();

    public void Initialize(DecorRecord record, bool loadVisual = true)
    {
        Record = record.Clone();
        // Decor created while Space shows "Decor off" arrives hidden too.
        Hidden = SpaceDecorVisibility.HidesDecor;
        name = "Decor · " + (Definition != null ? Definition.Name : AssetId);
        ApplyWorldPose(Record);
        CacheLoadedPose();
        if (loadVisual && Definition != null && Definition.IsAvailable)
            StartCoroutine(LoadVisual(++_loadVersion));
    }

    /// <summary>
    /// A prefab load is a coroutine on this object, so being deactivated
    /// mid-load (Space entry parks decor) would leave the item without art.
    /// Finish the load when the object comes back.
    /// </summary>
    void OnEnable()
    {
        if (Visual != null || Record == null || Definition == null || !Definition.IsAvailable) return;
        IsLoading = false;
        StartCoroutine(LoadVisual(++_loadVersion));
    }

    IEnumerator LoadVisual(int version)
    {
        IsLoading = true;
        yield return DecorLibrary.LoadPrefabAsync(Definition, prefab =>
        {
            if (this != null && version == _loadVersion && prefab != null)
                AttachVisual(prefab);
        });
        IsLoading = false;
        DecorController.NotifyUI();
    }

    public void AttachVisual(GameObject prefab)
    {
        if (Visual != null) { Visual.SetActive(false); Destroy(Visual); }
        Visual = Instantiate(prefab, transform, false);
        Visual.SetActive(true);
        Visual.name = "Visual";
        Visual.transform.localPosition = Vector3.zero;
        Visual.transform.localRotation = Quaternion.identity;
        Visual.transform.localScale = Definition != null ? Definition.DefaultScale : Vector3.one;
        _baseMaterials.Clear();
        _baseRenderers.Clear();
        foreach (Renderer renderer in Visual.GetComponentsInChildren<Renderer>(true))
        {
            _baseMaterials[renderer] = renderer.sharedMaterials;
            _baseRenderers[renderer] = renderer.enabled;
        }
        _baseColliders.Clear();
        foreach (Collider collider in Visual.GetComponentsInChildren<Collider>(true))
            _baseColliders[collider] = collider.enabled;
        // Asset prefabs are passive art. Never inherit dynamics into an editor scene.
        foreach (Rigidbody body in Visual.GetComponentsInChildren<Rigidbody>(true))
        { body.isKinematic = true; body.useGravity = false; }
        ApplyAppearance();
        SetPreview(IsPreview);
    }

    public void ApplyAppearance()
    {
        if (Visual == null || Definition == null) return;
        foreach (var pair in _baseMaterials)
            if (pair.Key != null) pair.Key.sharedMaterials = pair.Value;
        Definition.ApplyVariant(Visual, Record.VariantId);
        var properties = new MaterialPropertyBlock();
        foreach (Renderer renderer in Visual.GetComponentsInChildren<Renderer>(true))
        {
            if (Record.HasTint && Definition.SupportsColor)
            {
                Color tint = new Color(Record.TintR, Record.TintG, Record.TintB, Record.TintA);
                properties.SetColor("_BaseColor", tint);
                properties.SetColor("_Color", tint);
            }
            renderer.SetPropertyBlock(properties);
            properties.Clear();
        }
    }

    public void SetPreview(bool preview)
    {
        IsPreview = preview;
        ApplyVisibility();
    }

    /// <summary>View-only hide (see <see cref="Hidden"/>); no record, code or history change.</summary>
    public void SetHidden(bool hidden)
    {
        if (Hidden == hidden) return;
        Hidden = hidden;
        ApplyVisibility();
    }

    void ApplyVisibility()
    {
        bool hide = Hidden && !IsPreview;
        foreach (var pair in _baseRenderers)
            if (pair.Key != null) pair.Key.enabled = !hide && pair.Value;
        // Hidden decor is not pickable and not a placement or raycast hit.
        foreach (var pair in _baseColliders)
            if (pair.Key != null) pair.Key.enabled = !IsPreview && !hide && pair.Value;
    }

    public void ApplyWorldPose(DecorRecord record)
    {
        transform.SetPositionAndRotation(DecorScene.FromMetres(record.X, record.Y, record.Z),
            new Quaternion(record.RotationX, record.RotationY, record.RotationZ, record.RotationW));
        transform.localScale = new Vector3(record.ScaleX, record.ScaleY, record.ScaleZ);
    }

    public DecorRecord Capture()
    {
        FollowSurface();
        DecorRecord copy = Record.Clone();
        Vector3 p = DecorScene.ToMetres(transform.position);
        Quaternion q = transform.rotation;
        // Local attachment coordinates are authoritative. Legacy structural
        // replay quantizes supports to millimetres, and Unity normalizes
        // quaternions. Neither is an edit to the saved fallback world pose.
        // Exact comparisons still detect every actual transform edit or moved
        // parent, without introducing a spatial tolerance into serialization.
        if (!transform.position.Equals(_loadedPosition))
        { copy.X = p.x; copy.Y = p.y; copy.Z = p.z; }
        if (!q.Equals(_loadedRotation))
        { copy.RotationX = q.x; copy.RotationY = q.y; copy.RotationZ = q.z; copy.RotationW = q.w; }
        Vector3 s = transform.localScale;
        if (!s.Equals(_loadedScale))
        { copy.ScaleX = s.x; copy.ScaleY = s.y; copy.ScaleZ = s.z; }
        if (_surface != null)
            copy.SurfaceId = DecorSurface.Identity(_surface);
        return copy;
    }

    /// <summary>Logical attachment avoids changing structural roots used by beam tools.</summary>
    public void AttachTo(Transform surface, Vector3? worldNormal = null)
    {
        Vector3 normal = worldNormal ?? SupportNormal;
        _surface = surface;
        if (surface == null)
        {
            Record.ParentInstanceId = ""; Record.SurfaceId = "";
            Record.SurfaceNormalX = normal.x; Record.SurfaceNormalY = normal.y; Record.SurfaceNormalZ = normal.z;
            return;
        }
        DecorInstance parentDecor = surface.GetComponentInParent<DecorInstance>();
        SpaceInstance parentSpace = surface.GetComponentInParent<SpaceInstance>();
        Record.ParentInstanceId = parentDecor != null ? parentDecor.InstanceId :
            parentSpace != null ? parentSpace.instanceId : "";
        // For space pieces use their stable root identity and local pose.
        if (parentSpace != null && parentDecor == null) _surface = parentSpace.transform;
        Vector3 localNormal = Quaternion.Inverse(_surface.rotation) * normal;
        Record.SurfaceNormalX = localNormal.x; Record.SurfaceNormalY = localNormal.y; Record.SurfaceNormalZ = localNormal.z;
        Record.SurfaceId = DecorSurface.Identity(_surface);
        Vector3 p = DecorScene.ToMetres(_surface.InverseTransformPoint(transform.position));
        Quaternion q = Quaternion.Inverse(_surface.rotation) * transform.rotation;
        Record.LocalX = p.x; Record.LocalY = p.y; Record.LocalZ = p.z;
        Record.LocalRotationX = q.x; Record.LocalRotationY = q.y;
        Record.LocalRotationZ = q.z; Record.LocalRotationW = q.w;
        Vector3 scale = _surface.lossyScale;
        Record.LocalScaleX = transform.localScale.x / scale.x;
        Record.LocalScaleY = transform.localScale.y / scale.y;
        Record.LocalScaleZ = transform.localScale.z / scale.z;
    }

    public void ResolveAttachment(bool deferPose = false)
    {
        _surface = DecorSurface.Resolve(Record.ParentInstanceId, Record.SurfaceId, this);
        if (DecorSurface.WouldCycle(this, _surface)) _surface = null;
        if (!deferPose) SettleLoadedPose();
    }

    internal void SettleLoadedPose()
    {
        FollowSurface();
        CacheLoadedPose();
    }

    void CacheLoadedPose()
    {
        _loadedPosition = transform.position;
        _loadedRotation = transform.rotation;
        _loadedScale = transform.localScale;
    }

    void LateUpdate() { if (!IsPreview) FollowSurface(); }

    void FollowSurface(int depth = 0)
    {
        if (_surface == null || !_surface.gameObject.activeInHierarchy || IsPreview || depth > 64) return;
        DecorInstance parent = _surface.GetComponent<DecorInstance>();
        if (parent != null) parent.FollowSurface(depth + 1);
        Vector3 position = _surface.TransformPoint(DecorScene.FromMetres(Record.LocalX, Record.LocalY, Record.LocalZ));
        Quaternion rotation = _surface.rotation * new Quaternion(Record.LocalRotationX, Record.LocalRotationY, Record.LocalRotationZ, Record.LocalRotationW);
        if (transform.position != position || transform.rotation != rotation)
            transform.SetPositionAndRotation(position, rotation);
        Vector3 s = _surface.lossyScale;
        Vector3 scale = new Vector3(s.x * Record.LocalScaleX, s.y * Record.LocalScaleY, s.z * Record.LocalScaleZ);
        if (transform.localScale != scale) transform.localScale = scale;
    }

    public bool TryBounds(out Bounds bounds)
    {
        bounds = new Bounds(transform.position, Vector3.zero);
        if (Visual == null) return false;
        bool any = false;
        foreach (Renderer renderer in Visual.GetComponentsInChildren<Renderer>())
        {
            if (!renderer.enabled) continue;
            if (!any) bounds = renderer.bounds; else bounds.Encapsulate(renderer.bounds);
            any = true;
        }
        return any;
    }
}
