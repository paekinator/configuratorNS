using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Compiles bounded furniture intent to real catalogue parts. Failed
/// candidates restore original scene objects; success is one undo step.</summary>
public sealed class AIDesignGenerator : MonoBehaviour
{
    public bool IsRunning { get; private set; }
    static bool _anyRunning;
    BuildController _build;
    readonly List<BuiltObject> _built = new List<BuiltObject>();

    sealed class BuiltObject
    {
        public DesignSpecNormalizer.ResolvedObject plan;
        public readonly List<GameObject> roots = new List<GameObject>();
        public readonly List<GameObject> surfaces = new List<GameObject>();
        public Vector3[,] axes;
        public float baseY;
        public Quaternion yaw;
    }
    struct Parked
    {
        public Transform root, parent;
        public Vector3 position, scale;
        public Quaternion rotation;
    }

    public void Generate(DesignSpec spec, Action<DesignBuildReport> completed)
    {
        var report = new DesignBuildReport();
        if (IsRunning || _anyRunning) { report.message = "A design is already being built."; completed?.Invoke(report); return; }
        if (SpaceModeController.Active || BuildHistory.Suspended)
        { report.message = "Switch to the Design workspace before generating furniture."; completed?.Invoke(report); return; }
        if (!DesignSpecNormalizer.TryNormalize(spec, out DesignSpec normalized, out var resolved, report.warnings, out string error))
        { report.message = error; completed?.Invoke(report); return; }
        _build = Object.FindFirstObjectByType<BuildController>();
        if (_build == null || _build.partDatabase == null || _build.panelSlotManager == null)
        { report.message = "The configurator catalogue and panel manager must be loaded."; completed?.Invoke(report); return; }
        foreach (var p in resolved)
        {
            foreach (string id in new[] { "V" + p.postSize, "V" + p.rearPostSize, "H" + p.widthSize, "H" + p.depthSize })
                if (_build.partDatabase.GetRealPrefab(id) == null)
                { report.message = "Required catalogue part " + id + " is unavailable."; completed?.Invoke(report); return; }
        }
        report.normalizedSpec = normalized;
        StartCoroutine(GuardedGenerateRoutine(resolved, report, completed));
    }

    IEnumerator GuardedGenerateRoutine(List<DesignSpecNormalizer.ResolvedObject> plans, DesignBuildReport report, Action<DesignBuildReport> completed)
    {
        IEnumerator routine = GenerateRoutine(plans, report);
        try
        {
            bool more = true;
            while (more)
            {
                object next = null;
                try { more = routine.MoveNext(); if (more) next = routine.Current; }
                catch (Exception e)
                {
                    report.success = false;
                    report.message = "The design operation could not finish: " + e.Message;
                    more = false;
                }
                if (more) yield return next;
            }
        }
        finally
        {
            try { (routine as IDisposable)?.Dispose(); }
            catch (Exception e)
            {
                report.success = false;
                report.message = "The design operation could not finish: " + e.Message;
            }
            IsRunning = _anyRunning = false;
            if (!report.success && string.IsNullOrEmpty(report.message))
                report.message = "Design generation was interrupted.";
            // Even an exception during transaction setup/cleanup must release
            // the chat's awaiting state. All normal failures share this callback.
            completed?.Invoke(report);
        }
    }

    IEnumerator GenerateRoutine(List<DesignSpecNormalizer.ResolvedObject> plans, DesignBuildReport report)
    {
        BuildHistory history = BuildHistory.Instance;
        if (history == null || !history.TryBeginExternalRestore())
        { report.message = "Finish the current undo or load operation first."; yield break; }
        IsRunning = _anyRunning = true;
        _built.Clear();
        var parked = new List<Parked>();
        var controls = new List<Behaviour>();
        GameObject parking = null;
        bool oldFinish = FinishController.Instance != null && FinishController.Instance.IsOn;
        var groups = PartColorGroups.Snapshot();
        int oldPanel = FinishStyle.PanelSwatchCode, oldFrame = FinishStyle.DressingSwatchCode;
        bool committed = false, candidateStarted = false;
        try
        {
            SuspendInputs(controls);
            yield return null;
            history.CaptureBeforeExternalRestore();
            parking = new GameObject("Previous design during AI generation");
            parking.SetActive(false);
            try
            {
                DecorController.Ensure().CancelPlacement();
                DecorController.Ensure().Select(null);
                _build.SetCurrentPart(null);
                FinishController.Ensure().SetOn(false, announce: false);
                ParkCurrent(parking.transform, parked);
                candidateStarted = true;
                PartColorGroups.Restore(new List<ColorGroupRecord>());
                _build.panelSlotManager.RebuildConnectionsAndRescanSlots();
            }
            catch (Exception e) { report.message = e.Message; }
            yield return null;
            if (string.IsNullOrEmpty(report.message))
            {
                foreach (var plan in plans)
                {
                    try { _built.Add(BuildObject(plan, report)); }
                    catch (Exception e) { report.message = plan.spec.id + ": " + e.Message; }
                    if (!string.IsNullOrEmpty(report.message)) break;
                    yield return null;
                }
            }
            if (string.IsNullOrEmpty(report.message))
            {
                try
                {
                    PartColorTag.NotifyChanged();
                    FinishController.Ensure().SetOn(true, announce: false);
                    FinishController.Ensure().RefreshNow();
                }
                catch (Exception e) { report.message = e.Message; }
                yield return null;
            }
            if (string.IsNullOrEmpty(report.message))
            {
                IEnumerator furnishing = Furnish(report);
                bool more = true;
                while (more)
                {
                    object next = null;
                    try { more = furnishing.MoveNext(); if (more) next = furnishing.Current; }
                    catch (Exception e) { report.message = e.Message; more = false; }
                    if (more) yield return next;
                }
                (furnishing as IDisposable)?.Dispose();
            }
            if (string.IsNullOrEmpty(report.message))
            {
                yield return null;
                try
                {
                    _build.panelSlotManager.RebuildConnectionsAndRescanSlots();
                    FinishController.Ensure().RefreshNow();
                    ConfigurationModel model = ConfigurationCapture.Capture(_build);
                    if (model.Beams.Count == 0 || model.Panels.Count == 0)
                        throw new InvalidOperationException("The candidate did not produce a complete structure.");
                    report.configurationCode = ConfigurationCodec.Encode(model);
                    report.beamCount = model.Beams.Count; report.panelCount = model.Panels.Count; report.decorCount = model.Decor.Count;
                    foreach (BuiltObject b in _built) report.actualObjects.Add(Measure(b));
                    report.success = committed = true;
                    report.message = "Built " + _built.Count + " structures with " + model.Beams.Count + " frame parts, " + model.Panels.Count + " panels and " + model.Decor.Count + " accessories.";
                    Destroy(parking); parking = null;
                }
                catch (Exception e) { report.message = e.Message; }
            }
            if (!committed)
            {
                if (candidateStarted) DestroyCurrent();
                yield return null;
                RestoreParked(parked);
                PartColorGroups.Restore(groups);
                FinishStyle.ApplyDesignPalette(oldPanel, oldFrame);
                _build.panelSlotManager.RebuildConnectionsAndRescanSlots();
                FinishController.Ensure().SetOn(oldFinish, announce: false);
                PartColorTag.NotifyChanged();
                report.message = "Your previous design was kept. " + report.message;
                Destroy(parking); parking = null;
            }
            yield return null;
        }
        finally
        {
            if (parking != null)
            {
                if (!committed && candidateStarted) DestroyCurrent();
                RestoreParked(parked);
                PartColorGroups.Restore(groups);
                FinishStyle.ApplyDesignPalette(oldPanel, oldFrame);
                _build.panelSlotManager.RebuildConnectionsAndRescanSlots();
                FinishController.Ensure().SetOn(oldFinish, announce: false);
                Destroy(parking);
            }
            foreach (Behaviour control in controls) if (control != null) control.enabled = true;
            history.EndExternalRestore(committed);
            IsRunning = _anyRunning = false;
        }
        if (committed)
        {
            try { FrameDesign(report.normalizedSpec); }
            catch (Exception e) { report.warnings.Add("The design was built; camera framing was unavailable: " + e.Message); }
        }
    }

    BuiltObject BuildObject(DesignSpecNormalizer.ResolvedObject p, DesignBuildReport report)
    {
        var b = new BuiltObject { plan = p, yaw = Quaternion.Euler(0, UnityYaw(p.spec), 0), axes = new Vector3[p.spec.bays + 1, p.depthBays + 1] };
        var poses = new List<TemplatePartPose>();
        for (int x = 0; x <= p.spec.bays; x++)
        for (int z = 0; z <= p.depthBays; z++)
        {
            string id = "V" + (z == p.depthBays ? p.rearPostSize : p.postSize);
            Vector3 local = Mm(x * p.widthSpanMm - p.WidthSpan * .5f, 0, z * p.depthSpanMm - p.DepthSpan * .5f);
            Vector3 at = Mm(p.spec.xMm, 0, p.spec.zMm) + b.yaw * local;
            Quaternion rotation = Quaternion.Euler(_build.v3RotationEuler);
            if (_build.partDatabase.TryGet(id, out var entry) && entry.overrideVPlacement) rotation = Quaternion.Euler(entry.vRotationEuler);
            poses.Add(new TemplatePartPose(id, at, rotation, "Generated " + p.spec.id));
        }
        BuildController.BatchPlaceResult posts = _build.PlacePartsBatch(poses, seatVerticalsOnFloor: true, validateOverlap: true);
        if (posts.Placed != poses.Count) throw new InvalidOperationException("One or more vertical frames overlap or could not be placed.");
        b.roots.AddRange(posts.Instances);
        for (int x = 0; x <= p.spec.bays; x++)
        for (int z = 0; z <= p.depthBays; z++)
        {
            GameObject post = posts.Instances[x * (p.depthBays + 1) + z];
            if (!FrameOverlapResolver.TryBuildRecord(post.transform, out var record))
                throw new InvalidOperationException("A vertical frame has no measurable connection axis.");
            b.axes[x, z] = new Vector3(record.Center.x, 0, record.Center.z);
            b.baseY = Mathf.Min(record.EndA.y, record.EndB.y);
            PartColorTag.SetWholeFrameColor(post.transform, PartColor.Of(ColorCode(p.spec.frameColor, "silver")), notify: false);
        }
        var edges = new HashSet<string>(StringComparer.Ordinal);
        var rows = new SortedSet<int>(p.rows);
        if (p.spec.backPanel || p.spec.sidePanels || p.spec.kind == "wardrobe" || p.spec.kind == "divider") rows.Add(0);
        foreach (int row in rows)
            for (int x = 0; x < p.spec.bays; x++)
            for (int z = 0; z < p.depthBays; z++)
                Ring(b, x, z, row, edges);
        if (p.rearPostSize > p.postSize)
            for (int x = 0; x < p.spec.bays; x++)
                Edge(b, b.axes[x, p.depthBays], b.axes[x + 1, p.depthBays], p.rearPostSize - 1, p.widthSize, edges);

        _build.panelSlotManager.RebuildConnectionsAndRescanSlots();
        int custom = 0;
        foreach (int row in p.rows)
            for (int x = 0; x < p.spec.bays; x++)
            for (int z = 0; z < p.depthBays; z++)
            {
                Vector3 center = (b.axes[x, z] + b.axes[x + 1, z + 1]) * .5f;
                center.y = b.baseY + row * NeospaceUnits.ModuleMeters;
                GameObject panel = PanelAt(center, Vector3.up, p.spec.panelColor, ref custom);
                b.roots.Add(panel); b.surfaces.Add(panel);
            }
        var rowList = new List<int>(rows);
        for (int i = 1; i < rowList.Count; i++)
        {
            int low = rowList[i - 1], high = rowList[i];
            if (p.spec.backPanel || p.spec.kind == "wardrobe" || p.spec.kind == "divider")
                for (int x = 0; x < p.spec.bays; x++)
                    Wall(b, b.axes[x, p.depthBays], b.axes[x + 1, p.depthBays], low, high, b.yaw * Vector3.back, p.spec.accentColor, ref custom,
                        bothFaces: p.spec.kind == "bed" || p.spec.kind == "divider");
            if (p.spec.sidePanels || p.spec.kind == "wardrobe")
                for (int z = 0; z < p.depthBays; z++)
                {
                    Wall(b, b.axes[0, z], b.axes[0, z + 1], low, high, b.yaw * Vector3.right, p.spec.panelColor, ref custom);
                    Wall(b, b.axes[p.spec.bays, z], b.axes[p.spec.bays, z + 1], low, high, b.yaw * Vector3.left, p.spec.panelColor, ref custom);
                }
        }
        if (p.rearPostSize > p.postSize)
            for (int x = 0; x < p.spec.bays; x++)
                Wall(b, b.axes[x, p.depthBays], b.axes[x + 1, p.depthBays], p.postSize - 1, p.rearPostSize - 1,
                    b.yaw * Vector3.back, p.spec.accentColor, ref custom, bothFaces: true);
        // A mesh at the correct pose is insufficient: the actual attachment
        // graph must contain all of this object's frame parts in one module.
        ModuleSolver.Module module = null;
        foreach (ModuleSolver.Module candidate in ModuleSolver.FindAll(_build))
            if (candidate.Frames.Contains(posts.Instances[0].transform)) { module = candidate; break; }
        foreach (GameObject root in b.roots)
            if (root != null && root.GetComponent<BeamConnections>() != null &&
                (module == null || !module.Frames.Contains(root.transform)))
                throw new InvalidOperationException("The generated frame has a disconnected part: " + root.name);
        if (custom > 0) report.warnings.Add(p.spec.id + ": " + custom + " panel openings use the configurator's custom-size panels.");
        return b;
    }

    void Ring(BuiltObject b, int x, int z, int row, HashSet<string> edges)
    {
        Edge(b, b.axes[x,z], b.axes[x+1,z], row, b.plan.widthSize, edges);
        Edge(b, b.axes[x+1,z], b.axes[x+1,z+1], row, b.plan.depthSize, edges);
        Edge(b, b.axes[x+1,z+1], b.axes[x,z+1], row, b.plan.widthSize, edges);
        Edge(b, b.axes[x,z+1], b.axes[x,z], row, b.plan.depthSize, edges);
    }
    void Edge(BuiltObject b, Vector3 a, Vector3 c, int row, int size, HashSet<string> edges)
    {
        a.y = c.y = b.baseY + row * NeospaceUnits.ModuleMeters;
        string one = PointKey(a), two = PointKey(c);
        string key = string.CompareOrdinal(one, two) < 0 ? one + ":" + two : two + ":" + one;
        if (!edges.Add(key)) return;
        var before = new HashSet<Transform>();
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None)) before.Add(conn.transform.root);
        if (!_build.TryPlaceConnectorSpan("H" + size, a, c, out string reason))
            throw new InvalidOperationException("Cannot connect H" + size + " at row " + row + ": " + reason);
        int added = 0;
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
            if (!before.Contains(conn.transform.root) &&
                (_build.ghostLayerMask.value & (1 << conn.transform.root.gameObject.layer)) == 0 &&
                StructureClipboard.CleanPartId(conn.transform.root.name) != null)
            {
                GameObject go = conn.transform.root.gameObject;
                b.roots.Add(go);
                PartColorTag.SetWholeFrameColor(go.transform, PartColor.Of(ColorCode(b.plan.spec.frameColor, "silver")), notify: false);
                added++;
            }
        if (added != 1) throw new InvalidOperationException("The connector preview passed but the real H" + size + " did not commit.");
    }
    /// <summary>The DesignSpec turns furniture counter-clockwise seen from above
    /// (90 puts the back toward -x, the left wall), which is how a plan is
    /// normally read. Unity's Y rotation runs the other way, so it is negated
    /// here once. Without this a shelf on the left wall faced the wall.</summary>
    static float UnityYaw(DesignObject o) => Mathf.Repeat(-o.yawDegrees, 360f);

    /// <summary>A panel covers one face of an opening. Headboards and dividers
    /// are seen from behind, so <paramref name="bothFaces"/> closes the rear
    /// face too; storage backs stand against a wall and stay single-sided.</summary>
    void Wall(BuiltObject b, Vector3 a, Vector3 c, int low, int high, Vector3 normal, string color, ref int custom, bool bothFaces = false)
    {
        Vector3 center = (a + c) * .5f;
        center.y = b.baseY + (low + high) * .5f * NeospaceUnits.ModuleMeters;
        b.roots.Add(PanelAt(center, normal, color, ref custom));
        if (bothFaces) b.roots.Add(PanelAt(center, -normal, color, ref custom));
    }
    GameObject PanelAt(Vector3 center, Vector3 normal, string color, ref int custom)
    {
        PanelSlotHandle best = null; float distance = NeospaceUnits.Mm(32);
        foreach (PanelSlotHandle slot in Object.FindObjectsByType<PanelSlotHandle>(FindObjectsSortMode.None))
        {
            if (Mathf.Abs(Vector3.Dot(slot.normal.normalized, normal.normalized)) < .98f) continue;
            float d = Vector3.Distance(slot.center, center);
            if (d < distance) { best = slot; distance = d; }
        }
        if (best == null) throw new InvalidOperationException("No genuine panel opening was detected at " + PointKey(center) + ".");
        int side = Vector3.Dot(best.normal, normal) >= 0 ? 1 : -1;
        GameObject panel = _build.panelSlotManager.PlacePanel(best, side);
        if (panel == null) throw new InvalidOperationException("A generated panel was refused by the slot validator.");
        PartColorTag.SetPanelColor(panel, PartColor.Of(ColorCode(color, "ivory")), notify: false);
        PanelInstance pi = panel.GetComponent<PanelInstance>();
        if (pi != null && (pi.sizeA == 0 || pi.sizeB == 0 || !Catalogue.IsValidPanelPair(pi.sizeA, pi.sizeB))) custom++;
        return panel;
    }

    IEnumerator Furnish(DesignBuildReport report)
    {
        if (report.normalizedSpec.decor.Length > 0)
        {
            foreach (DesignDecor decor in report.normalizedSpec.decor)
            {
                DecorAssetDefinition def = DecorLibrary.Find(decor.assetId);
                if (def == null || !def.IsAvailable) { report.warnings.Add("Accessory unavailable: " + decor.assetId); continue; }
                var r = new DecorRecord { InstanceId = Guid.NewGuid().ToString("N"), AssetId = decor.assetId, VariantId = decor.variantId,
                    X = decor.xMm / 1000, Y = decor.yMm / 1000, Z = decor.zMm / 1000,
                    ScaleX = def.AllowResize ? decor.scaleX : 1, ScaleY = def.AllowResize ? decor.scaleY : 1, ScaleZ = def.AllowResize ? decor.scaleZ : 1 };
                SetRotation(r, decor.yawDegrees);
                if (def.SupportsColor && ColorUtility.TryParseHtmlString(decor.colorHex, out Color tint))
                { r.HasTint = true; r.TintR = tint.r; r.TintG = tint.g; r.TintB = tint.b; }
                DecorInstance item = DecorScene.Create(r);
                for (int frame = 0; item != null && item.IsLoading && frame < 300; frame++) yield return null;
                if (item == null || item.IsMissing) throw new InvalidOperationException("Could not load accessory " + decor.assetId);
                Transform support = !string.IsNullOrEmpty(decor.surfaceObjectId)
                    ? FindSupport(Mm(decor.xMm, decor.yMm, decor.zMm), decor.surfaceObjectId) : null;
                Seat(item, Mm(decor.xMm, decor.yMm, decor.zMm), support);
            }
            DecorScene.NotifyChanged();
            yield break;
        }
        foreach (BuiltObject b in _built)
        {
            DesignObject o = b.plan.spec;
            if (o.kind == "bed")
            {
                string variant = MattressVariant(b.plan.WidthSpan - 35, b.plan.DepthSpan - 35);
                if (variant == null) { report.warnings.Add(o.id + ": no catalogue mattress fits the generated platform."); continue; }
                Vector3 center = Mm(o.xMm, 0, o.zMm);
                Transform support = FindSupport(center, o.id);
                center.y = SurfaceTop(b);
                DecorInstance mattress = MakeDecor("neospace.decor.mattress", center, UnityYaw(o), variant);
                for (int f = 0; mattress != null && mattress.IsLoading && f < 300; f++) yield return null;
                if (mattress == null || mattress.IsMissing) { report.warnings.Add("Mattress model unavailable."); continue; }
                Seat(mattress, center, support);
                Vector3 size = mattress.Definition.GetSizeMm(variant == "queen" ? null : variant);
                float mattressTop = mattress.TryBounds(out Bounds mb) ? mb.max.y : center.y + NeospaceUnits.Mm(size.y);
                int pillows = size.x > 1200 ? 2 : 1;
                for (int n = 0; n < pillows; n++)
                {
                    Vector3 at = center + b.yaw * Mm(pillows == 2 ? (n == 0 ? -size.x * .24f : size.x * .24f) : 0, 0, size.z * .5f - 280);
                    at.y = mattressTop;
                    DecorInstance pillow = MakeDecor("neospace.decor.sleeping-pillow", at, UnityYaw(o));
                    for (int f = 0; pillow != null && pillow.IsLoading && f < 300; f++) yield return null;
                    if (pillow != null && !pillow.IsMissing) Seat(pillow, at, mattress.transform);
                }
                Vector3 throwAt = center + b.yaw * Mm(size.x * .18f, 0, -size.z * .25f); throwAt.y = mattressTop;
                DecorInstance blanket = MakeDecor("neospace.decor.throw-or-blanket", throwAt, UnityYaw(o) + 8);
                for (int f = 0; blanket != null && blanket.IsLoading && f < 300; f++) yield return null;
                if (blanket != null && !blanket.IsMissing) { blanket.transform.localScale = new Vector3(1.6f, 1, 1.5f); Seat(blanket, throwAt, mattress.transform); }
            }
            else if (o.kind == "bedside" || o.kind == "desk" || o.kind == "shelf" || o.kind == "bench")
            {
                string asset = o.kind == "desk" ? "neospace.decor.laptop" : o.kind == "bedside" ? "neospace.decor.desk-lamp" : "neospace.decor.small-potted-plant";
                Vector3 at = Mm(o.xMm, 0, o.zMm); at.y = SurfaceTop(b);
                DecorInstance item = MakeDecor(asset, at, UnityYaw(o) + 180);
                for (int f = 0; item != null && item.IsLoading && f < 300; f++) yield return null;
                if (item != null && !item.IsMissing) Seat(item, at, FindSupport(at, o.id));
            }
        }
        DecorScene.NotifyChanged();
    }

    static string MattressVariant(float width, float depth)
    {
        DecorAssetDefinition def = DecorLibrary.Find("neospace.decor.mattress");
        if (def == null || !def.IsAvailable) return null;
        string best = null; float area = 0;
        foreach (string id in new[] { "single", "long-single", "king-single", "double", "queen", "king", "super-king" })
        {
            if (id != "queen" && def.FindVariant(id) == null) continue;
            Vector3 size = def.GetSizeMm(id == "queen" ? null : id);
            if (size.x <= width && size.z <= depth && size.x * size.z > area) { best = id; area = size.x * size.z; }
        }
        return best;
    }
    static DecorInstance MakeDecor(string asset, Vector3 at, float yaw, string variant = null)
    {
        DecorAssetDefinition def = DecorLibrary.Find(asset);
        if (def == null || !def.IsAvailable) return null;
        Vector3 metres = DecorScene.ToMetres(at);
        var r = new DecorRecord { InstanceId = Guid.NewGuid().ToString("N"), AssetId = asset, VariantId = variant == "queen" ? null : variant, X = metres.x, Y = metres.y, Z = metres.z };
        SetRotation(r, yaw);
        return DecorScene.Create(r);
    }
    static void SetRotation(DecorRecord r, float yaw)
    { Quaternion q = Quaternion.Euler(0, yaw, 0); r.RotationX = q.x; r.RotationY = q.y; r.RotationZ = q.z; r.RotationW = q.w; }
    static void Seat(DecorInstance item, Vector3 at, Transform support)
    {
        if (item.TryBounds(out Bounds bounds)) item.transform.position += new Vector3(at.x - bounds.center.x, at.y - bounds.min.y, at.z - bounds.center.z);
        if (support != null) item.AttachTo(support, Vector3.up);
    }
    Transform FindSupport(Vector3 at, string objectId)
    {
        Transform result = null; float score = float.PositiveInfinity;
        foreach (BuiltObject b in _built)
        {
            if (!string.IsNullOrEmpty(objectId) && b.plan.spec.id != objectId) continue;
            foreach (GameObject surface in b.surfaces)
                if (BoundsOf(surface, out Bounds bounds))
                {
                    float d = Vector2.Distance(new Vector2(at.x, at.z), new Vector2(bounds.center.x, bounds.center.z));
                    if (at.y > 0) d += Mathf.Abs(at.y - bounds.max.y);
                    else d -= bounds.max.y * .001f;
                    if (d < score) { score = d; result = surface.transform; }
                }
        }
        return result;
    }
    static float SurfaceTop(BuiltObject b)
    { float y = 0; foreach (GameObject go in b.surfaces) if (BoundsOf(go, out Bounds bounds)) y = Mathf.Max(y, bounds.max.y); return y; }
    static bool BoundsOf(GameObject go, out Bounds bounds)
    {
        bounds = default; bool any = false;
        foreach (Renderer renderer in go.GetComponentsInChildren<Renderer>())
        { if (!renderer.enabled) continue; if (!any) { bounds = renderer.bounds; any = true; } else bounds.Encapsulate(renderer.bounds); }
        return any;
    }
    static DesignObjectDimensions Measure(BuiltObject b)
    {
        var o = b.plan.spec;
        bool any = false; Bounds local = default; Quaternion inverse = Quaternion.Inverse(b.yaw);
        foreach (GameObject root in b.roots)
            if (root != null && BoundsOf(root, out Bounds world))
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = world.center + Vector3.Scale(world.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    corner = inverse * corner;
                    if (!any) { local = new Bounds(corner, Vector3.zero); any = true; } else local.Encapsulate(corner);
                }
        return new DesignObjectDimensions { id = o.id, kind = o.kind,
            widthMm = any ? Mathf.RoundToInt(NeospaceUnits.ToMm(local.size.x)) : o.widthMm,
            depthMm = any ? Mathf.RoundToInt(NeospaceUnits.ToMm(local.size.z)) : o.depthMm,
            heightMm = any ? Mathf.RoundToInt(NeospaceUnits.ToMm(local.size.y)) : Mathf.Max(o.heightMm, o.headboardHeightMm),
            xMm = o.xMm, zMm = o.zMm, yawDegrees = o.yawDegrees };
    }
    static int ColorCode(string value, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            int named = FinishStyle.CodeOf(value.Trim().ToLowerInvariant());
            if (named != 0) return named;
            if (FinishStyle.TryCustomColorCode(value, out int custom)) return custom;
        }
        return FinishStyle.CodeOf(fallback);
    }
    static Vector3 Mm(float x, float y, float z) => new Vector3(NeospaceUnits.Mm(x), NeospaceUnits.Mm(y), NeospaceUnits.Mm(z));
    static string PointKey(Vector3 p) => Mathf.RoundToInt(NeospaceUnits.ToMm(p.x)) + "," + Mathf.RoundToInt(NeospaceUnits.ToMm(p.y)) + "," + Mathf.RoundToInt(NeospaceUnits.ToMm(p.z));

    void ParkCurrent(Transform parent, List<Parked> parked)
    {
        foreach (Transform root in CurrentRoots())
        {
            BeamConnections connection = root.GetComponent<BeamConnections>();
            if (connection != null) connection.ReleaseAll();
            parked.Add(new Parked { root = root, parent = root.parent, position = root.localPosition, rotation = root.localRotation, scale = root.localScale });
            root.SetParent(parent, true);
        }
        ClearSlots();
    }
    static void RestoreParked(List<Parked> parked)
    {
        foreach (Parked p in parked) if (p.root != null)
        { p.root.SetParent(p.parent, false); p.root.SetLocalPositionAndRotation(p.position, p.rotation); p.root.localScale = p.scale; }
        parked.Clear();
    }
    HashSet<Transform> CurrentRoots()
    {
        var roots = new HashSet<Transform>();
        foreach (BeamConnections b in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
        {
            Transform r = b.transform.root;
            if ((_build.ghostLayerMask.value & (1 << r.gameObject.layer)) == 0 && StructureClipboard.CleanPartId(r.name) != null) roots.Add(r);
        }
        foreach (PanelInstance p in Object.FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
            if ((_build.ghostLayerMask.value & (1 << p.gameObject.layer)) == 0) roots.Add(p.transform);
        foreach (DecorInstance d in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None)) if (!d.IsPreview) roots.Add(d.transform);
        return roots;
    }
    void DestroyCurrent()
    {
        FinishController.Ensure().SetOn(false, announce: false);
        foreach (Transform root in CurrentRoots())
        { BeamConnections c = root.GetComponent<BeamConnections>(); if (c != null) c.ReleaseAll(); root.gameObject.SetActive(false); Destroy(root.gameObject); }
        ClearSlots();
    }
    static void ClearSlots()
    {
        foreach (PanelSlotHandle slot in Object.FindObjectsByType<PanelSlotHandle>(FindObjectsSortMode.None))
        { slot.panelPlus = null; slot.panelMinus = null; if (slot.blocker != null) slot.blocker.gameObject.SetActive(false); }
    }
    static void SuspendInputs(List<Behaviour> controls)
    {
        foreach (Behaviour c in Object.FindObjectsByType<Behaviour>(FindObjectsSortMode.None))
        {
            if (!c.enabled || !(c is BuildController || c is GhostController || c is PanelGhostController || c is TemplateSession ||
                c is GuidedModeController || c is FreePartSession || c is MarqueeSelectionController || c is MoveGizmoController ||
                c is BeamResizeSession || c is PanelLayerMover || c is StructureClipboard || c is SpaceModeController ||
                c is SpaceInteractionController || c is SelectionManager || c is DecorController ||
                c is PartColorSelection || c is UnityEngine.EventSystems.EventSystem)) continue;
            c.enabled = false; controls.Add(c);
        }
    }

    /// <summary>Frame visible furniture at the requested angle, leaving the dock
    /// and open AI panel clear. Uses the normal navigable CAD camera.</summary>
    public static void FrameDesign(DesignSpec spec)
    {
        CameraControlManager manager = Object.FindFirstObjectByType<CameraControlManager>();
        if (manager != null) { manager.EnsureInitialized(); manager.SetCad(); }
        CadCameraController cad = manager != null ? manager.cadController : Object.FindFirstObjectByType<CadCameraController>();
        if (cad == null) return;
        float yaw = spec != null && !float.IsNaN(spec.cameraYawDegrees) && !float.IsInfinity(spec.cameraYawDegrees)
            ? spec.cameraYawDegrees : -35;
        float pitch = spec != null && !float.IsNaN(spec.cameraPitchDegrees) && !float.IsInfinity(spec.cameraPitchDegrees)
            ? Mathf.Clamp(spec.cameraPitchDegrees, 15, 60) : 30;
        var content = new List<Bounds>();
        BuildController build = Object.FindFirstObjectByType<BuildController>();
        int ghostMask = build != null ? build.ghostLayerMask.value : 0;
        foreach (Renderer renderer in Object.FindObjectsByType<Renderer>(FindObjectsSortMode.None))
        {
            if (!renderer.enabled || !renderer.gameObject.activeInHierarchy || renderer is LineRenderer || renderer is SpriteRenderer ||
                (ghostMask & (1 << renderer.gameObject.layer)) != 0) continue;
            DecorInstance decor = renderer.GetComponentInParent<DecorInstance>();
            if (decor != null && decor.IsPreview) continue;
            if (decor == null && renderer.GetComponentInParent<BeamConnections>() == null &&
                renderer.GetComponentInParent<PanelInstance>() == null && renderer.GetComponentInParent<FinishPartRef>() == null) continue;
            if (renderer.bounds.size.magnitude > 500) continue;
            content.Add(renderer.bounds);
        }
        if (content.Count > 0) cad.FrameContentBounds(content, yaw, pitch, .75f);
        else cad.ShowPreset(yaw, animate: false);
    }

    public static DesignSpec SampleBedroom()
    {
        return new DesignSpec { title = "Sage studio bedroom", summary = "A low bed, matching bedside tables, open shelving and a compact study desk.",
            roomWidthMm = 6500, roomDepthMm = 6000, cameraYawDegrees = -35, cameraPitchDegrees = 27,
            assumptions = new[] { "Room dimensions are provisional; geometry and connector fit are checked, not structural loading." },
            objects = new[] {
                new DesignObject { id="bed", kind="bed", xMm=0,zMm=440,widthMm=1800,depthMm=2150,heightMm=400,bays=2,headboardHeightMm=1100,panelColor="#E8DFD3",frameColor="#E8DFD3",accentColor="#617C6E" },
                new DesignObject { id="left-bedside", kind="bedside", xMm=-1320,zMm=1144,widthMm=550,depthMm=550,heightMm=570,levels=2,panelColor="#D3A382",frameColor="#D3A382",accentColor="#617C6E" },
                new DesignObject { id="right-bedside", kind="bedside", xMm=1320,zMm=1144,widthMm=550,depthMm=550,heightMm=570,levels=2,panelColor="#D3A382",frameColor="#D3A382",accentColor="#617C6E" },
                new DesignObject { id="shelves", kind="shelf", xMm=-2464,zMm=0,widthMm=1100,depthMm=400,heightMm=1820,levels=5,yawDegrees=90,panelColor="#E8DFD3",frameColor="#617C6E",accentColor="#617C6E",backPanel=true },
                new DesignObject { id="desk", kind="desk", xMm=2112,zMm=-1496,widthMm=1450,depthMm=750,heightMm=760,panelColor="#E8DFD3",frameColor="#617C6E" },
                new DesignObject { id="bench", kind="bench", xMm=0,zMm=-1496,widthMm=1450,depthMm=550,heightMm=400,panelColor="#D3A382",frameColor="#E8DFD3" }
            } };
    }
}
