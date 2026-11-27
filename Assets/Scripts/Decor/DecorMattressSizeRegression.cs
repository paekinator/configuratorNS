#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>
/// Exercises the authored mattress models in an isolated copy of the actual
/// configurator scene. The dimensions below are the Australian size contract,
/// independent of catalogue metadata or generated bounds. No substitute art.
/// </summary>
public static class DecorMattressSizeRegression
{
    public const string AssetId = "neospace.decor.mattress";

    public readonly struct SizeCase
    {
        public readonly string Id, Name;
        public readonly int WidthMm, LengthMm;
        public SizeCase(string id, string name, int widthMm, int lengthMm)
        { Id = id; Name = name; WidthMm = widthMm; LengthMm = lengthMm; }
    }

    public static readonly SizeCase[] Sizes =
    {
        new SizeCase("single", "Single", 920, 1880),
        new SizeCase("long-single", "Long Single", 920, 2030),
        new SizeCase("king-single", "King Single", 1070, 2030),
        new SizeCase("double", "Double", 1370, 1880),
        new SizeCase("", "Queen", 1530, 2030),
        new SizeCase("king", "King", 1830, 2030),
        new SizeCase("super-king", "Super King", 2030, 2030)
    };

    public static IEnumerator RunAll(Action<string> failure)
    {
        int checks = 0;
        var failures = new List<string>();
        void Check(bool pass, string message)
        {
            checks++;
            if (pass) return;
            failures.Add(message);
            failure("Mattress sizes: " + message);
        }

        BuildController build = Object.FindFirstObjectByType<BuildController>();
        BuildHistory history = Object.FindFirstObjectByType<BuildHistory>();
        DecorAssetDefinition family = DecorLibrary.Find(AssetId);
        Check(build != null && history != null, "The current configurator scene provides its build and history controllers.");
        Check(family != null && family.IsAvailable, "The authored mattress family must be installed; this suite cannot skip missing art.");
        if (build == null || history == null || family == null || !family.IsAvailable) yield break;
        Check(family.DefaultVariantName == "Queen" && family.Variants != null && family.Variants.Length == 6,
            "Queen remains the default and six named alternatives are registered.");
        Check(family.ShowDimensions, "Mattresses expose their selected physical dimensions.");

        SpaceModeController mode = Object.FindFirstObjectByType<SpaceModeController>();
        if (SpaceModeController.Active && mode != null) { mode.ExitSpaceMode(); yield return Frames(2); }
        ConfigurationModel before = ConfigurationCapture.Capture(build);
        bool wasSuspended = BuildHistory.Suspended;
        Camera originalCamera = build.cam;
        GameObject cameraObject = null;
        var raycasterStates = new Dictionary<GraphicRaycaster, bool>();
        DecorController controller = DecorController.Ensure();
        ConfigurationRestorer restorer = ConfigurationCode.GetOrCreateRestorer(build);
        BuildHistory.Suspended = false;
        history.ClearAll();
        yield return Frames(6);

        try
        {
            var uniqueIds = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < Sizes.Length; i++)
            {
                SizeCase size = Sizes[i];
                string id = InstanceId(size);
                DecorInstance item = DecorScene.Create(new DecorRecord
                {
                    InstanceId = id, AssetId = AssetId, VariantId = size.Id,
                    X = (i - 3) * 3f, Y = 0f, Z = 0f
                });
                yield return Until(() => item != null && !item.IsLoading, 300);
                Check(item != null && !item.IsMissing && uniqueIds.Add(item.InstanceId),
                    size.Name + " loads as its own editable instance with a unique stable id.");
                if (item == null || item.IsMissing) continue;
                CheckGeometry(item, size, Check);
                Vector3 declared = family.GetSizeMm(size.Id);
                Check(Mathf.Abs(declared.x - size.WidthMm) <= .1f && Mathf.Abs(declared.z - size.LengthMm) <= .1f,
                    size.Name + " declares the same physical width and length as the required size.");
                controller.Select(item);
                Check(controller.Selected == item, size.Name + " is accepted by the normal selection controls.");
                controller.RotateSelected(i * 13f);
                // Imported configurations can contain custom scales. Keep one
                // in this fixture so replay covers that field as well as pose.
                if (i == Sizes.Length - 1) item.transform.localScale = new Vector3(1.04f, .95f, 1.02f);
            }
            controller.Select(null);
            DecorScene.NotifyChanged();
            yield return Frames(3);
            string saved = ConfigurationCode.Encode(build);
            ConfigurationModel decoded = ConfigurationCodec.Decode(saved);
            Check(decoded.Decor.Count == 7 && uniqueIds.Count == 7,
                "One ordinary configuration contains seven distinct mattress instances.");
            foreach (SizeCase size in Sizes)
                Check(decoded.Decor.Exists(record => record.InstanceId == InstanceId(size) && record.VariantId == size.Id && record.AssetId == AssetId),
                    size.Name + " persists its stable library, instance and size identifiers.");
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/mattress-sizes.ns1", saved);

            DecorScene.Clear();
            yield return Frames(2);
            Check(DecorScene.Capture().Count == 0, "Closing the fixture removes all live mattress instances.");
            bool done = false;
            ConfigurationRestorer.Report report = default;
            restorer.Restore(decoded, value => { report = value; done = true; });
            yield return Until(() => done, 300);
            yield return Until(AllLoaded, 300);
            Check(done && report.Succeeded && report.DecorUnavailable == 0,
                "The existing configuration restorer resolves every mattress size.");
            Check(ConfigurationCode.Encode(build) == saved,
                "Save, clear and reopen preserves all seven ids, sizes and exact transforms.");
            foreach (SizeCase size in Sizes)
            {
                DecorInstance item = Find(InstanceId(size));
                Check(item != null && !item.IsMissing, size.Name + " remains an editable scene object after reopening.");
                if (item != null && !item.IsMissing) CheckGeometry(item, size, Check);
            }
            foreach (string legacyId in new[] { "", "single", "king" })
                Check(decoded.Decor.Exists(record => record.VariantId == legacyId) &&
                    (legacyId == "" || family.FindVariant(legacyId) != null),
                    "Previously saved size id '" + legacyId + "' still resolves unchanged.");

            // Changing an existing size must enter the same history as every
            // other decor edit, and operate on a restored live object.
            string editedId = InstanceId(Sizes[4]);
            DecorInstance edited = Find(editedId);
            Check(edited != null, "The restored Queen is available for editing.");
            if (edited != null)
            {
                controller.Select(edited);
                controller.SetVariant("double");
                yield return Frames(3);
                Check(Find(editedId)?.Record.VariantId == "double", "The existing size control changes a restored Queen to Double.");
                history.Undo();
                yield return Until(() => !history.IsRestoring && AllLoaded(), 300);
                Check(Find(editedId)?.Record.VariantId == "", "Undo restores the former Queen size.");
                history.Redo();
                yield return Until(() => !history.IsRestoring && AllLoaded(), 300);
                edited = Find(editedId);
                Check(edited != null && edited.Record.VariantId == "double", "Redo reapplies the Double size.");
                if (edited != null)
                {
                    CheckGeometry(edited, Sizes[3], Check);
                    controller.Select(edited);
                    controller.RotateSelected(19f);
                    edited.transform.position += DecorScene.FromMetres(.123f, 0f, .234f);
                    DecorScene.NotifyChanged();
                    yield return Frames(3);
                    string editedSave = ConfigurationCode.Encode(build);
                    Check(editedSave != saved && ConfigurationCodec.Decode(editedSave).Decor.Exists(record => record.InstanceId == editedId && record.VariantId == "double"),
                        "A subsequent ordinary save contains the edited size and moved/rotated pose.");
                    DecorScene.Clear();
                    yield return Frames(2);
                    done = false;
                    restorer.Restore(ConfigurationCodec.Decode(editedSave), value => { report = value; done = true; });
                    yield return Until(() => done, 300);
                    yield return Until(AllLoaded, 300);
                    Check(done && report.Succeeded && ConfigurationCode.Encode(build) == editedSave,
                        "The edited sizes and poses survive a second save/clear/reopen cycle exactly.");
                }
            }

            // Duplicate through the actual placement controller onto the
            // larger mattress's real surface. Mattresses are surface items;
            // the test must not bypass that rule with an artificial floor.
            DecorInstance source = Find(InstanceId(Sizes[5]));
            DecorInstance support = Find(InstanceId(Sizes[6]));
            Check(source != null && support != null, "The King and Super King are available for a supported duplication.");
            if (source != null) source.transform.rotation = Quaternion.identity;
            if (support != null) support.transform.rotation = Quaternion.identity;
            DecorScene.NotifyChanged();
            yield return Frames(3);
            cameraObject = new GameObject("Mattress validation camera");
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false; camera.orthographic = true; camera.orthographicSize = 35f;
            camera.nearClipPlane = .01f; camera.farClipPlane = 300f;
            Vector3 placement = support != null ? support.transform.position : Vector3.zero;
            if (support != null && support.TryBounds(out Bounds supportBounds)) placement.y = supportBounds.max.y;
            camera.transform.SetPositionAndRotation(placement + Vector3.up * 100f, Quaternion.Euler(90f, 0f, 0f));
            build.cam = camera;
            foreach (GraphicRaycaster raycaster in Object.FindObjectsByType<GraphicRaycaster>(FindObjectsSortMode.None))
            { raycasterStates.Add(raycaster, raycaster.enabled); raycaster.enabled = false; }
            yield return Frames(2);
            Check(source != null && source.Record.VariantId == "king", "An existing King is available for duplication.");
            if (source != null && support != null)
            {
                controller.Select(source);
                controller.DuplicateSelected();
                yield return Until(() => !controller.IsLoading, 300);
                Physics.SyncTransforms();
                Check(controller.IsPlacing && DecorScene.Capture().Count == 7,
                    "Duplicate creates a preview without adding an unconfirmed saved instance.");
                bool valid = controller.UpdatePreview(camera.WorldToScreenPoint(placement));
                Check(valid, "The duplicate King has a valid preview on the larger mattress's actual support surface.");
                bool committed = valid && controller.CommitPlacement();
                Check(committed, "Duplicate confirms through the normal placement control.");
                yield return Frames(3);
                if (committed)
                {
                    DecorInstance duplicate = controller.Selected;
                    string duplicateId = duplicate != null ? duplicate.InstanceId : null;
                    Check(duplicate != null && duplicateId != source.InstanceId && duplicate.Record.VariantId == "king" && DecorScene.Capture().Count == 8,
                        "The duplicate retains King geometry under a new unique saved id.");
                    Check(duplicate != null && duplicate.Record.ParentInstanceId == support.InstanceId,
                        "The confirmed duplicate retains its real decor-surface attachment.");
                    if (duplicate != null) CheckGeometry(duplicate, Sizes[5], Check);
                    history.Undo();
                    yield return Until(() => !history.IsRestoring && AllLoaded(), 300);
                    Check(Find(duplicateId) == null && DecorScene.Capture().Count == 7, "Undo removes only the newly placed copy.");
                    history.Redo();
                    yield return Until(() => !history.IsRestoring && AllLoaded(), 300);
                    duplicate = Find(duplicateId);
                    Check(duplicate != null && duplicate.Record.VariantId == "king" && DecorScene.Capture().Count == 8,
                        "Redo restores the copy with the same instance id and King size.");
                    if (duplicate != null)
                    {
                        controller.Select(duplicate);
                        controller.DeleteSelected();
                        yield return Frames(3);
                        Check(DecorScene.Capture().Count == 7 && !ConfigurationCodec.Decode(ConfigurationCode.Encode(build)).Decor.Exists(record => record.InstanceId == duplicateId),
                            "Deleting the copy removes it from subsequent saves.");
                        history.Undo();
                        yield return Until(() => !history.IsRestoring && AllLoaded(), 300);
                        Check(Find(duplicateId)?.Record.VariantId == "king", "Undo deletion restores the correct size.");
                        history.Redo();
                        yield return Until(() => !history.IsRestoring && AllLoaded(), 300);
                        Check(Find(duplicateId) == null, "Redo deletion removes the restored copy.");
                    }
                }
            }
        }
        finally
        {
            controller.CancelPlacement(); controller.Select(null);
            build.cam = originalCamera;
            foreach (var state in raycasterStates) if (state.Key != null) state.Key.enabled = state.Value;
            if (cameraObject != null) Object.Destroy(cameraObject);
            DecorScene.Clear();
            BuildHistory.Suspended = wasSuspended;
        }

        bool cleaned = false;
        restorer.Restore(before, _ => cleaned = true);
        yield return Until(() => cleaned, 300);
        Check(cleaned, "The surrounding validation scene is restored for subsequent suites.");
        Directory.CreateDirectory("Logs");
        File.WriteAllText("Logs/mattress-sizes-verification.txt", checks + " checks; " + failures.Count + " failures\n" + string.Join("\n", failures));
        Debug.Log("Mattress sizes runtime regression: " + checks + " checks; " + failures.Count + " failures.");
    }

    static void CheckGeometry(DecorInstance item, SizeCase size, Action<bool, string> check)
    {
        Transform models = item.Visual != null ? item.Visual.transform.Find("Models") : null;
        check(models != null, size.Name + " has the authored variant model group.");
        if (models == null) return;
        string expected = string.IsNullOrEmpty(size.Id) ? "default" : size.Id;
        int active = 0;
        foreach (Transform model in models)
        {
            if (model.gameObject.activeSelf) active++;
            check(model.gameObject.activeSelf == (model.name == expected),
                size.Name + " activates only Models/" + expected + "; Models/" + model.name + " is " + (model.gameObject.activeSelf ? "on" : "off") + ".");
        }
        check(active == 1, size.Name + " has exactly one active geometry choice.");
        // Mesh local bounds avoid the world AABB inflation caused by rotation.
        // Undo/replay can rotate and resize the item without changing its
        // nominal authored size. Include all active LODs in their own frame.
        bool measured = false;
        Bounds geometry = default;
        foreach (Renderer renderer in item.Visual.GetComponentsInChildren<Renderer>())
            if (renderer.enabled) Encapsulate(item.transform, renderer.transform, renderer.localBounds, ref geometry, ref measured);
        Vector3 mm = DecorScene.ToMetres(geometry.size) * 1000f;
        check(measured && Mathf.Abs(mm.x - size.WidthMm) <= 1f && Mathf.Abs(mm.z - size.LengthMm) <= 1f,
            size.Name + " authored footprint is " + size.WidthMm + " × " + size.LengthMm + " mm (measured " + mm.x.ToString("F2") + " × " + mm.z.ToString("F2") + ").");
        check(measured && Mathf.Abs(NeospaceUnits.ToMm(geometry.min.y)) <= 1f &&
            Mathf.Abs(NeospaceUnits.ToMm(geometry.center.x)) <= 1f && Mathf.Abs(NeospaceUnits.ToMm(geometry.center.z)) <= 1f,
            size.Name + " keeps a bottom-centre pivot for every size.");

        bool collided = false;
        Bounds collision = default;
        int colliderCount = 0;
        foreach (Collider collider in item.Visual.GetComponentsInChildren<Collider>())
        {
            if (!collider.enabled || collider.isTrigger) continue;
            colliderCount++;
            var box = collider as BoxCollider;
            check(box != null, size.Name + " uses its authored passive box selection collider.");
            if (box != null) Encapsulate(item.transform, box.transform, new Bounds(box.center, box.size), ref collision, ref collided);
        }
        Vector3 collisionMm = DecorScene.ToMetres(collision.size) * 1000f;
        check(colliderCount == 1 && collided, size.Name + " exposes only its selected variant's collider.");
        check(collided && Mathf.Abs(collisionMm.x - size.WidthMm) <= 1f && Mathf.Abs(collisionMm.z - size.LengthMm) <= 1f &&
            Mathf.Abs(NeospaceUnits.ToMm(collision.min.y)) <= 1f,
            size.Name + " picking/placement collider follows the exact footprint and bottom pivot.");
    }

    static void Encapsulate(Transform item, Transform part, Bounds bounds, ref Bounds result, ref bool any)
    {
        for (int x = -1; x <= 1; x += 2)
        for (int y = -1; y <= 1; y += 2)
        for (int z = -1; z <= 1; z += 2)
        {
            Vector3 point = item.InverseTransformPoint(part.TransformPoint(bounds.center + Vector3.Scale(bounds.extents, new Vector3(x, y, z))));
            if (any) result.Encapsulate(point); else { result = new Bounds(point, Vector3.zero); any = true; }
        }
    }

    static string InstanceId(SizeCase size) => "mattress-size-" + (string.IsNullOrEmpty(size.Id) ? "queen" : size.Id);
    static DecorInstance Find(string id)
    {
        foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!item.IsPreview && item.InstanceId == id) return item;
        return null;
    }
    static bool AllLoaded()
    {
        foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (item.IsLoading) return false;
        return true;
    }
    static IEnumerator Frames(int count) { for (int i = 0; i < count; i++) yield return null; }
    static IEnumerator Until(Func<bool> ready, int frames)
    { for (int i = 0; i < frames && !ready(); i++) yield return null; }
}
#endif
