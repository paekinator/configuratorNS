using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns a saved piece (its configuration code) into placeable Space Mode
/// content.
///
/// For each distinct piece code a frozen MASTER group is built once: the code
/// is decoded and replayed through the normal restore pipeline — but shifted
/// far off-camera so nothing flashes on screen — then every spawned part is
/// reparented under one group, every script and collider is stripped
/// (renderers only), the pivot is normalised to the footprint centre on the
/// floor, and a single box collider is added for picking. Ghosts and placed
/// instances are then plain clones of that master — instant and cheap.
///
/// Masters are cached per (piece id + code), so overwriting a piece later
/// yields a fresh master while existing instances keep their old geometry.
/// </summary>
public class PieceInstanceFactory : MonoBehaviour
{
    public BuildController buildController;

    /// <summary>
    /// Built far away so the staging never shows on screen. Must stay a
    /// multiple of 88 mm: the master pivot is quantized to the module
    /// lattice, which only preserves grid alignment if the staging shift
    /// kept the parts ON the lattice.
    /// </summary>
    const int StagingOffsetMm = 2272 * 88;   // 199 936 mm ≈ 200 m

    /// <summary>
    /// Fallback tint, used only when no ghost material exists to borrow. The
    /// scene answers "which one?" in one colour now, so this is that colour
    /// rather than a second blue of its own — see UIThemeController.
    /// </summary>
    static Color GhostTint
    {
        get
        {
            Color c = UIThemeController.HighlightColor;
            c.a = 0.45f;
            return c;
        }
    }

    readonly Dictionary<string, GameObject> _masters = new Dictionary<string, GameObject>();
    readonly Queue<(string pieceId, string code, Action<GameObject> onReady)> _queue =
        new Queue<(string, string, Action<GameObject>)>();
    Material _ghostMaterial;
    bool _building;

    public bool IsBuilding => _building;

    /// <summary>
    /// Fetch (or build) the frozen master for a piece and hand it to
    /// <paramref name="onReady"/>; null when the code cannot be restored.
    /// Requests arriving while a build runs are queued, not dropped — a
    /// pasted space may need several masters in a row.
    /// </summary>
    public void GetMaster(string pieceId, string code, Action<GameObject> onReady)
    {
        string key = pieceId + "|" + code;
        if (_masters.TryGetValue(key, out GameObject cached) && cached != null)
        {
            onReady?.Invoke(cached);
            // Keep draining: when a build finishes, the queue head often
            // resolves from this fresh cache — without this, the remaining
            // queued requests stall until the NEXT GetMaster call (symptom:
            // loading a space placed only some of its pieces on first try).
            ProcessQueue();
            return;
        }

        if (_building)
        {
            _queue.Enqueue((pieceId, code, onReady));
            return;
        }

        // Never stage while an undo, redo or clear is mid-flight in Design:
        // its replay would land inside the sheltered window and be parked as
        // if it were the staged design. Wait for it to finish, then retry.
        if (!SpaceModeController.Active && BuildHistory.Instance != null && BuildHistory.Instance.IsRestoring)
        {
            _queue.Enqueue((pieceId, code, onReady));
            if (!_waitingForHistory)
                StartCoroutine(RetryAfterHistory());
            return;
        }

        ConfigurationCodeValidation check = ConfigurationCode.Validate(code);
        if (!check.IsValid)
        {
            SelectionStatus.Set("This design can't be loaded: " + check.Error, 6f);
            onReady?.Invoke(null);
            ProcessQueue();
            return;
        }

        // Shift the whole model off-camera for staging.
        for (int i = 0; i < check.Model.Beams.Count; i++)
        {
            BeamRecord b = check.Model.Beams[i];
            b.XMm += StagingOffsetMm;
            check.Model.Beams[i] = b;
        }
        for (int i = 0; i < check.Model.Panels.Count; i++)
        {
            PanelRecord p = check.Model.Panels[i];
            p.XMm += StagingOffsetMm;
            check.Model.Panels[i] = p;
        }

        _building = true;
        // The piece's own colour groups are in force while it is prepared
        // (its frozen parts bake their group colour in), then the table of
        // whatever is being built comes back: a piece never leaks its groups
        // into the space or the live design.
        List<ColorGroupRecord> groupsBefore = PartColorGroups.Snapshot();
        // The restorer is a transactional REPLACE of whatever build is live:
        // it parks every active beam and panel and destroys the parking on
        // success, so staging while a design is on screen would erase that
        // design. Space hides the build before it enters; a Design-mode
        // request (an imported code, a block ghost) gets the same shelter
        // here, for the few frames the staging takes.
        DesignShelter shelter = ShelterDesignBuild();
        var restorer = ConfigurationCode.GetOrCreateRestorer(buildController);
        try
        {
            restorer.Restore(check.Model, report =>
            {
                _building = false;
                GameObject master = null;
                try
                {
                    // A rejected transactional restore leaves the previous scene intact.
                    // Never freeze that retained geometry as if it belonged to this piece.
                    master = report.Succeeded ? HarvestMaster(key) : null;
                    PartColorGroups.Restore(groupsBefore);
                }
                finally
                {
                    ReleaseDesignBuild(shelter);
                }
                if (master == null)
                    SelectionStatus.Set(report.Succeeded
                        ? "This design could not be prepared for placing."
                        : "This design could not be prepared for placing: " + report.Error, 6f);
                try { onReady?.Invoke(master); }
                finally { ProcessQueue(); }
            }, includeDecor: false);
        }
        catch
        {
            // Restore never reached its callback: give the build back now.
            _building = false;
            ReleaseDesignBuild(shelter);
            throw;
        }
    }

    void ProcessQueue()
    {
        if (_building || _queue.Count == 0)
            return;
        (string pieceId, string code, Action<GameObject> onReady) = _queue.Dequeue();
        GetMaster(pieceId, code, onReady);
    }

    bool _waitingForHistory;

    IEnumerator RetryAfterHistory()
    {
        _waitingForHistory = true;
        while (BuildHistory.Instance != null && BuildHistory.Instance.IsRestoring)
            yield return null;
        _waitingForHistory = false;
        ProcessQueue();
    }

    // ------------------------------------------------------------------
    // Sheltering the live Design build while a master is staged
    // ------------------------------------------------------------------

    /// <summary>What was put out of the restorer's reach, and how to give it back.</summary>
    sealed class DesignShelter
    {
        public readonly List<GameObject> Roots = new List<GameObject>();
        public bool HistorySuspended;
        public bool FinishOn;
    }

    /// <summary>
    /// Outside Space, hide the live build exactly as Space Mode does on entry
    /// (SpaceModeController.CollectBuildRoots) and suspend piece history, so
    /// the restorer parks nothing of the design's and records no undo step
    /// for the staging. Returns null in Space, where the build is already
    /// hidden.
    /// </summary>
    DesignShelter ShelterDesignBuild()
    {
        if (SpaceModeController.Active)
            return null;

        var shelter = new DesignShelter();
        foreach (Transform root in CollectLiveBuildRoots())
        {
            root.gameObject.SetActive(false);
            shelter.Roots.Add(root.gameObject);
        }
        shelter.HistorySuspended = BuildHistory.Suspended;
        BuildHistory.Suspended = true;
        // No controller yet counts as "off", as the restorer's own rollback does.
        shelter.FinishOn = FinishController.Instance != null && FinishController.Instance.IsOn;
        return shelter;
    }

    /// <summary>
    /// Bring the sheltered build back: roots active, history as it was, the
    /// finish toggle where the person left it (the restorer flips it for the
    /// staged model), and the slot manager re-read against the live frames.
    /// </summary>
    void ReleaseDesignBuild(DesignShelter shelter)
    {
        if (shelter == null)
            return;

        foreach (GameObject root in shelter.Roots)
            if (root != null)
                root.SetActive(true);
        BuildHistory.Suspended = shelter.HistorySuspended;
        FinishController.Ensure().SetOn(shelter.FinishOn, announce: false);
        // The toggle may already read as wanted (SetOn then does nothing), yet
        // the dressing was generated for the staged model: re-dress the
        // design that just came back rather than wait for the next poll.
        FinishController.NotifyStructureChanged();
        FindFirstObjectByType<PanelSlotManager>()?.RebuildConnectionsAndRescanSlots();
    }

    /// <summary>
    /// Roots of every placed beam and panel (ghosts excluded) — the parts the
    /// restorer would park. Decor stays where it is: a staging restore runs
    /// with includeDecor false and never touches it, and hiding a decor item
    /// mid-load would cut its prefab load short.
    /// </summary>
    List<Transform> CollectLiveBuildRoots()
    {
        var roots = new HashSet<Transform>();
        int ghostMask = buildController != null ? buildController.ghostLayerMask.value : 0;

        foreach (SelectableBeam beam in FindObjectsByType<SelectableBeam>(FindObjectsSortMode.None))
            AddBeamRoot(beam.transform.root);
        foreach (BeamConnections conn in FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
            AddBeamRoot(conn.transform.root);
        // The panel object itself, never its transform.root: panels share one
        // "PanelsRoot" container, and hiding that would hide (and orphan) the
        // panels the restorer is about to create for the master.
        foreach (PanelInstance pi in FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
        {
            if ((ghostMask & (1 << pi.gameObject.layer)) == 0)
                roots.Add(pi.transform);
        }
        return new List<Transform>(roots);

        void AddBeamRoot(Transform root)
        {
            if (root != null &&
                (ghostMask & (1 << root.gameObject.layer)) == 0 &&
                StructureClipboard.CleanPartId(root.name) != null)
                roots.Add(root);
        }
    }

    /// <summary>
    /// Collect everything the restore just spawned into one frozen group.
    /// </summary>
    GameObject HarvestMaster(string key)
    {
        var parts = new HashSet<Transform>();
        int ghostMask = buildController != null ? buildController.ghostLayerMask.value : 0;

        foreach (BeamConnections conn in FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
        {
            Transform root = conn.transform.root;
            if ((ghostMask & (1 << root.gameObject.layer)) == 0 &&
                StructureClipboard.CleanPartId(root.name) != null)
                parts.Add(root);
        }

        // Panels live under the shared "PanelsRoot" container — take the panel
        // OBJECT, never its transform.root, or the whole container (with every
        // other panel in the scene) would be swallowed into this master.
        foreach (PanelInstance pi in FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
        {
            if ((ghostMask & (1 << pi.gameObject.layer)) == 0)
                parts.Add(pi.transform);
        }

        if (parts.Count == 0)
            return null;

        var master = new GameObject("PieceMaster_" + key.GetHashCode().ToString("X8"));
        master.transform.SetParent(transform, false);

        foreach (Transform part in parts)
        {
            if (part.TryGetComponent(out BeamConnections conn))
                conn.ReleaseAll();
            part.SetParent(master.transform, true);
        }

        // The slot manager still holds references to the panels we just took
        // (slot.panelPlus/Minus). Break those links now, otherwise its next
        // rescan would "preserve" the panels by ripping them back out of the
        // frozen master.
        foreach (PanelSlotHandle slot in FindObjectsByType<PanelSlotHandle>(FindObjectsSortMode.None))
        {
            if (slot.panelPlus != null && slot.panelPlus.transform.IsChildOf(master.transform))
                slot.panelPlus = null;
            if (slot.panelMinus != null && slot.panelMinus.transform.IsChildOf(master.transform))
                slot.panelMinus = null;
            if (slot.blocker != null)
                slot.blocker.gameObject.SetActive(slot.HasAnyPanel());
        }

        // Group colours become explicit before the piece is frozen: the
        // piece's group table does not travel with the master.
        PartColorTag.FreezeAll(master);
        Freeze(master);

        // Pivot: footprint centre at floor level, snapped onto the piece's
        // own POST-CENTRE lattice. Instances snap their pivot to world grid
        // multiples, so with the pivot on the post lattice every post centre
        // lands exactly on a grid intersection — the same alignment build
        // mode uses (posts snap to grid points there). Rounding the bounds
        // centre alone left posts ~half a profile off the grid lines.
        Bounds bounds = RendererBounds(master);
        float module = NeospaceUnits.ModuleMeters;
        Vector3 shift;
        if (TryPostAnchor(master, out Vector3 anchor))
        {
            shift = new Vector3(
                anchor.x + Mathf.Round((bounds.center.x - anchor.x) / module) * module,
                bounds.min.y,
                anchor.z + Mathf.Round((bounds.center.z - anchor.z) / module) * module);
        }
        else
        {
            shift = new Vector3(
                Mathf.Round(bounds.center.x / module) * module,
                bounds.min.y,
                Mathf.Round(bounds.center.z / module) * module);
        }
        foreach (Transform child in master.transform)
            child.position -= shift;

        // Write the pivot down in the BLOCK's own coordinates, so anything
        // else placing this block measures from the same point. The staging
        // shift is X-only and is taken back out here; what remains is where
        // the pivot sits among the millimetres the code stores.
        master.AddComponent<PieceMasterInfo>().ModelPivot =
            shift - new Vector3(NeospaceUnits.Mm(StagingOffsetMm), 0f, 0f);

        var box = master.AddComponent<BoxCollider>();
        box.center = new Vector3(
            bounds.center.x - shift.x,
            bounds.size.y * 0.5f,
            bounds.center.z - shift.z);
        box.size = bounds.size;

        master.SetActive(false);
        _masters[key] = master;
        return master;
    }

    /// <summary>
    /// Strip every script and collider — pure geometry remains. Must be
    /// IMMEDIATE (not deferred Destroy), because the master may be cloned in
    /// this very frame and deferred-destroyed components would survive in
    /// the clones. [RequireComponent] chains can block a single pass, so
    /// sweep a few times until everything is gone.
    /// </summary>
    static void Freeze(GameObject group)
    {
        for (int pass = 0; pass < 4; pass++)
        {
            var scripts = group.GetComponentsInChildren<MonoBehaviour>(true);
            int stripped = 0;
            foreach (MonoBehaviour mb in scripts)
            {
                // Part colours are data, not behaviour: frozen copies keep
                // them so the piece shows the colours it was saved with.
                if (mb == null || mb is PartColorTag)
                    continue;
                DestroyImmediate(mb);
                stripped++;
            }
            if (stripped == 0)
                break;
        }
        foreach (Rigidbody rb in group.GetComponentsInChildren<Rigidbody>(true))
            if (rb != null)
                DestroyImmediate(rb);
        foreach (Collider col in group.GetComponentsInChildren<Collider>(true))
            if (col != null)
                DestroyImmediate(col);
    }

    /// <summary>
    /// World centre of one vertical post in the harvested master — the
    /// reference for the piece's frame lattice.
    /// </summary>
    static bool TryPostAnchor(GameObject master, out Vector3 anchor)
    {
        foreach (Transform child in master.transform)
        {
            string id = StructureClipboard.CleanPartId(child.name);
            if (id == null || !BeamPartUtility.IsVertical(id))
                continue;

            var renderers = child.GetComponentsInChildren<Renderer>(false);
            if (renderers.Length == 0)
                continue;
            Bounds b = renderers[0].bounds;
            for (int i = 1; i < renderers.Length; i++)
                b.Encapsulate(renderers[i].bounds);
            anchor = b.center;
            return true;
        }
        anchor = Vector3.zero;
        return false;
    }

    static Bounds RendererBounds(GameObject group)
    {
        // Active renderers only: disabled leftovers (e.g. slot blockers)
        // would inflate the footprint.
        var renderers = group.GetComponentsInChildren<Renderer>(false);
        if (renderers.Length == 0)
            return new Bounds(group.transform.position, Vector3.zero);

        Bounds bounds = renderers[0].bounds;
        for (int i = 1; i < renderers.Length; i++)
            bounds.Encapsulate(renderers[i].bounds);
        return bounds;
    }

    // ------------------------------------------------------------------
    // Clones
    // ------------------------------------------------------------------

    public SpaceInstance CreateInstance(GameObject master,
        string pieceId, string pieceName, string code, float price,
        Vector3 position, float yawDegrees, bool createDecor = true)
    {
        GameObject go = Instantiate(master);
        go.name = "Piece_" + pieceName;
        go.transform.SetParent(null, true);
        go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yawDegrees, 0f));
        go.SetActive(true);

        var instance = go.AddComponent<SpaceInstance>();
        instance.pieceId = pieceId;
        instance.pieceName = pieceName;
        instance.code = code;
        instance.price = price;
        var masterBox = master.GetComponent<BoxCollider>();
        instance.size = masterBox.size;
        instance.footprintCenter = masterBox.center;
        if (createDecor) CreateDecorForInstance(instance);
        return instance;
    }

    /// <summary>
    /// Furnishings remain independent editable objects when a saved build
    /// becomes a block. Returns what was created (callers may ignore it);
    /// decor arriving while Space shows "Decor off" is created hidden.
    /// </summary>
    public List<DecorInstance> CreateDecorForInstance(SpaceInstance instance)
    {
        ConfigurationModel model = ConfigurationCodec.Decode(instance.code);
        PieceMasterInfo info = instance.GetComponent<PieceMasterInfo>();
        Vector3 pivot = info != null ? info.ModelPivot : Vector3.zero;
        return SpawnDecor(model, instance.transform, pivot, instance.instanceId, preview: false);
    }

    /// <summary>
    /// Spawn a model's decor around a placed copy of its structure. Each
    /// record's position in the code is measured from the block's own origin;
    /// <paramref name="pivot"/> (the master's <see cref="PieceMasterInfo"/>)
    /// takes it to the copy's local frame and <paramref name="root"/> to the
    /// world. Top-level decor is parented to <paramref name="parentId"/> (a
    /// Space piece id) with its local pose recomputed, or left free at its
    /// world pose when there is no parent — the photo stage has no piece.
    /// Decor-on-decor keeps its chain through fresh ids, so several placements
    /// of one block never collide. Previews are excluded from captures and
    /// history, unpickable, and never hidden by "Decor off".
    /// </summary>
    List<DecorInstance> SpawnDecor(ConfigurationModel model, Transform root, Vector3 pivot, string parentId, bool preview)
    {
        var created = new List<DecorInstance>();
        if (model == null || model.Decor.Count == 0) return created;
        var ids = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DecorRecord r in model.Decor) ids[r.InstanceId] = Guid.NewGuid().ToString("N");
        foreach (DecorRecord source in model.Decor)
        {
            DecorRecord record = source.Clone();
            record.InstanceId = ids[source.InstanceId];
            Vector3 local = new Vector3(NeospaceUnits.Mm(source.X * 1000f), NeospaceUnits.Mm(source.Y * 1000f), NeospaceUnits.Mm(source.Z * 1000f)) - pivot;
            Vector3 world = root.TransformPoint(local);
            Quaternion localRotation = new Quaternion(source.RotationX, source.RotationY, source.RotationZ, source.RotationW);
            Quaternion rotation = root.rotation * localRotation;
            record.X = NeospaceUnits.ToMm(world.x) / 1000f;
            record.Y = NeospaceUnits.ToMm(world.y) / 1000f;
            record.Z = NeospaceUnits.ToMm(world.z) / 1000f;
            record.RotationX = rotation.x; record.RotationY = rotation.y; record.RotationZ = rotation.z; record.RotationW = rotation.w;
            record.SurfaceId = null;
            if (!string.IsNullOrEmpty(source.ParentInstanceId) && ids.TryGetValue(source.ParentInstanceId, out string parent))
            {
                record.ParentInstanceId = parent;
            }
            else if (!string.IsNullOrEmpty(parentId))
            {
                record.ParentInstanceId = parentId;
                Vector3 normal = SourceSurfaceNormal(source);
                record.SurfaceNormalX = normal.x; record.SurfaceNormalY = normal.y; record.SurfaceNormalZ = normal.z;
                record.LocalX = NeospaceUnits.ToMm(local.x) / 1000f;
                record.LocalY = NeospaceUnits.ToMm(local.y) / 1000f;
                record.LocalZ = NeospaceUnits.ToMm(local.z) / 1000f;
                record.LocalRotationX = localRotation.x; record.LocalRotationY = localRotation.y;
                record.LocalRotationZ = localRotation.z; record.LocalRotationW = localRotation.w;
                record.LocalScaleX = record.ScaleX; record.LocalScaleY = record.ScaleY; record.LocalScaleZ = record.ScaleZ;
            }
            else
            {
                // Free: the world pose is the whole truth, and the support
                // normal is expressed in world space like any free record's
                // (SourceSurfaceNormal gives it in the block's own frame).
                record.ParentInstanceId = null;
                Vector3 normal = root.rotation * SourceSurfaceNormal(source);
                record.SurfaceNormalX = normal.x; record.SurfaceNormalY = normal.y; record.SurfaceNormalZ = normal.z;
            }
            DecorInstance instance = DecorScene.Create(record);
            if (preview) instance.SetPreview(true);
            created.Add(instance);
        }
        DecorScene.ResolveAttachments(created);
        return created;
    }

    // ------------------------------------------------------------------
    // Photo stage (library card thumbnails)
    // ------------------------------------------------------------------

    /// <summary>
    /// An active, complete copy of a block for photographing: the frozen
    /// structure and the code's decor, posed together off camera at the
    /// staging position. The cached master itself is inactive and must stay
    /// untouched (every later placement clones it), so the picture is taken
    /// of a clone. Decor is spawned as previews: never captured, never in
    /// history, never hidden by "Decor off". Decor art loads asynchronously —
    /// wait until no item <see cref="DecorInstance.IsLoading"/> before the
    /// shot, then <see cref="DestroyPhotoStage"/>.
    /// </summary>
    public GameObject CreatePhotoStage(GameObject master, string code, List<DecorInstance> decorOut)
    {
        GameObject stage = Instantiate(master);
        stage.name = "PiecePhotoStage";
        stage.transform.SetParent(null, true);
        stage.transform.SetPositionAndRotation(new Vector3(NeospaceUnits.Mm(StagingOffsetMm), 0f, 0f), Quaternion.identity);
        stage.SetActive(true);

        PieceMasterInfo info = stage.GetComponent<PieceMasterInfo>();
        Vector3 pivot = info != null ? info.ModelPivot : Vector3.zero;
        List<DecorInstance> decor = SpawnDecor(ConfigurationCodec.Decode(code), stage.transform, pivot, null, preview: true);
        decorOut?.AddRange(decor);
        return stage;
    }

    /// <summary>Take the photo stage down; deactivated first so same-frame scene scans no longer see it.</summary>
    public void DestroyPhotoStage(GameObject stage, List<DecorInstance> decor)
    {
        if (decor != null)
        {
            foreach (DecorInstance instance in decor)
            {
                if (instance == null) continue;
                instance.gameObject.SetActive(false);
                Destroy(instance.gameObject);
            }
        }
        if (stage != null)
        {
            stage.SetActive(false);
            Destroy(stage);
        }
    }

    /// <summary>
    /// World bounds of a photo stage: the structure's active renderers plus
    /// every decor item that has art. False when nothing draws, so the
    /// caller can skip a picture rather than frame an empty box.
    /// </summary>
    public static bool TryStageBounds(GameObject stage, IEnumerable<DecorInstance> decor, out Bounds bounds)
    {
        var result = new Bounds();
        bool any = false;
        if (stage != null)
        {
            foreach (Renderer r in stage.GetComponentsInChildren<Renderer>(false))
            {
                if (r == null || !r.enabled) continue;
                if (!any) { result = r.bounds; any = true; }
                else result.Encapsulate(r.bounds);
            }
        }
        if (decor != null)
        {
            foreach (DecorInstance instance in decor)
            {
                if (instance == null || !instance.TryBounds(out Bounds b)) continue;
                if (!any) { result = b; any = true; }
                else result.Encapsulate(b);
            }
        }
        bounds = result;
        return any && result.size.sqrMagnitude > 1e-8f;
    }

    static Vector3 SourceSurfaceNormal(DecorRecord record)
    {
        Vector3 normal = new Vector3(record.SurfaceNormalX, record.SurfaceNormalY, record.SurfaceNormalZ);
        if (string.IsNullOrEmpty(record.SurfaceId) && string.IsNullOrEmpty(record.ParentInstanceId)) return normal;
        Quaternion world = new Quaternion(record.RotationX, record.RotationY, record.RotationZ, record.RotationW);
        Quaternion local = new Quaternion(record.LocalRotationX, record.LocalRotationY, record.LocalRotationZ, record.LocalRotationW);
        return (world * Quaternion.Inverse(local)) * normal;
    }

    public static void DuplicateAttachedDecor(SpaceInstance source, SpaceInstance target)
    {
        List<DecorRecord> records = DecorScene.Capture();
        var ids = new Dictionary<string, string>(StringComparer.Ordinal) { [source.instanceId] = target.instanceId };
        var created = new List<DecorInstance>();
        // Include descendants even when the saved list puts children before parents.
        for (int pass = 0; pass <= records.Count; pass++)
        {
            bool added = false;
            foreach (DecorRecord record in records)
                if (!ids.ContainsKey(record.InstanceId) && !string.IsNullOrEmpty(record.ParentInstanceId) && ids.ContainsKey(record.ParentInstanceId))
                { ids[record.InstanceId] = Guid.NewGuid().ToString("N"); added = true; }
            if (!added) break;
        }
        foreach (DecorRecord original in records)
        {
            if (!ids.TryGetValue(original.InstanceId, out string id)) continue;
            DecorRecord record = original.Clone();
            record.InstanceId = id;
            record.ParentInstanceId = ids[original.ParentInstanceId];
            Vector3 old = new Vector3(NeospaceUnits.Mm(record.X * 1000f), NeospaceUnits.Mm(record.Y * 1000f), NeospaceUnits.Mm(record.Z * 1000f));
            Vector3 position = target.transform.TransformPoint(source.transform.InverseTransformPoint(old));
            Quaternion rotation = target.transform.rotation * Quaternion.Inverse(source.transform.rotation) * new Quaternion(record.RotationX, record.RotationY, record.RotationZ, record.RotationW);
            record.X = NeospaceUnits.ToMm(position.x) / 1000f; record.Y = NeospaceUnits.ToMm(position.y) / 1000f; record.Z = NeospaceUnits.ToMm(position.z) / 1000f;
            record.RotationX = rotation.x; record.RotationY = rotation.y; record.RotationZ = rotation.z; record.RotationW = rotation.w;
            created.Add(DecorScene.Create(record));
        }
        DecorScene.ResolveAttachments(created);
    }

    /// <summary>Translucent blue preview clone (collider disabled).</summary>
    public GameObject CreateGhost(GameObject master)
    {
        GameObject go = Instantiate(master);
        go.name = "PieceGhost";
        go.transform.SetParent(null, true);

        foreach (Collider col in go.GetComponentsInChildren<Collider>(true))
            col.enabled = false;

        Material ghostMat = GhostMaterial();
        foreach (Renderer rend in go.GetComponentsInChildren<Renderer>(true))
        {
            var mats = new Material[rend.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++)
                mats[i] = ghostMat;
            rend.sharedMaterials = mats;
            rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        go.SetActive(true);
        return go;
    }

    Material GhostMaterial()
    {
        if (_ghostMaterial != null)
            return _ghostMaterial;

        var ghostController = FindFirstObjectByType<GhostController>();
        if (ghostController != null && ghostController.validMaterial != null)
        {
            _ghostMaterial = ghostController.validMaterial;
        }
        else
        {
            _ghostMaterial = new Material(Shader.Find("Sprites/Default"));
            _ghostMaterial.color = GhostTint;
        }
        return _ghostMaterial;
    }

    Material _ghostBlockedMaterial;

    Material GhostBlockedMaterial()
    {
        if (_ghostBlockedMaterial != null)
            return _ghostBlockedMaterial;

        var ghostController = FindFirstObjectByType<GhostController>();
        if (ghostController != null && ghostController.invalidMaterial != null)
        {
            _ghostBlockedMaterial = ghostController.invalidMaterial;
        }
        else
        {
            _ghostBlockedMaterial = new Material(Shader.Find("Sprites/Default"));
            _ghostBlockedMaterial.color = new Color(0.95f, 0.30f, 0.25f, 0.45f);
        }
        return _ghostBlockedMaterial;
    }

    /// <summary>Repaint a placement ghost blue (fits) or red (would overlap).</summary>
    public void TintGhost(GameObject ghost, bool valid)
    {
        Material mat = valid ? GhostMaterial() : GhostBlockedMaterial();
        foreach (Renderer rend in ghost.GetComponentsInChildren<Renderer>(true))
        {
            var mats = new Material[rend.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++)
                mats[i] = mat;
            rend.sharedMaterials = mats;
        }
    }
}
