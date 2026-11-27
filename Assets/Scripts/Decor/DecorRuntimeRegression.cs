#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

/// <summary>Disposable geometry tests the editor mechanics, never enters the production library.</summary>
public static class DecorRuntimeRegression
{
    public static IEnumerator RunAll(Action<string> failure)
    {
        int checks = 0;
        void Check(bool value, string label) { checks++; if (!value) failure("Decor runtime: " + label); }
        BuildController build = Object.FindFirstObjectByType<BuildController>();
        BuildHistory history = BuildHistory.Instance;
        if (build == null || history == null) { failure("Decor runtime requires the configurator scene."); yield break; }
        // Every decor edit below is a Design-mode action; Space refuses them by design.
        var mode = Object.FindFirstObjectByType<SpaceModeController>();
        if (SpaceModeController.Active && mode != null) { mode.ExitSpaceMode(); yield return Frames(2); }
        ConfigurationModel before = ConfigurationCapture.Capture(build);
        Camera previousCam = build.cam;
        MarqueeSelectionController marquee = MarqueeSelectionController.Instance;
        Camera previousMarqueeCam = marquee != null ? marquee.cam : null;
        var fixtures = new GameObject("Disposable decor mechanics fixtures");
        var prefab = new GameObject("Test geometry, not production decor");
        prefab.transform.SetParent(fixtures.transform);
        GameObject mesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
        mesh.transform.SetParent(prefab.transform, false);
        mesh.transform.localScale = new Vector3(.2f, .1f, .2f);
        mesh.transform.localPosition = new Vector3(0, .05f, 0);
        var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        material.color = Color.gray;
        mesh.GetComponent<Renderer>().sharedMaterial = material;
        prefab.SetActive(false);
        var definition = new DecorAssetDefinition
        {
            Id = "validation.decor.fixture", Name = "Validation fixture", Category = "Validation",
            SizeMm = new Vector3(200,100,200), Placement = DecorPlacement.Floor | DecorPlacement.Surface | DecorPlacement.Wall,
            Ready = true, AllowResize = true, SupportsColor = true, PrefabResourcePath = "__transient_validation_prefab__"
        };
        DecorLibrary.RegisterTestAsset(definition, prefab);
        var cameraObject = new GameObject("Decor test camera"); cameraObject.transform.SetParent(fixtures.transform);
        Camera cam = cameraObject.AddComponent<Camera>(); cam.enabled = false;
        cam.transform.position = new Vector3(300, 30, -35);
        cam.transform.LookAt(new Vector3(300, 0, 0));
        cam.nearClipPlane = .01f; cam.farClipPlane = 1000;
        build.cam = cam;
        GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "Decor test floor"; floor.transform.SetParent(fixtures.transform);
        floor.layer = LayerMask.NameToLayer("Buildsurface");
        floor.transform.position = new Vector3(300, -.1f, 0); floor.transform.localScale = new Vector3(60, .2f, 60);
        DecorController controller = DecorController.Ensure();
        ConfigurationRestorer restorer = Object.FindFirstObjectByType<ConfigurationRestorer>();
        var ownRestorer = restorer == null;
        if (restorer == null) restorer = fixtures.AddComponent<ConfigurationRestorer>();
        restorer.buildController = build; restorer.panelSlotManager = build.panelSlotManager;
        bool wasSuspended = BuildHistory.Suspended;
        BuildHistory.Suspended = false;
        try
        {
            history.ClearAll(); yield return Frames(6);
            Physics.SyncTransforms();
            var dragObject = new GameObject("Disposable library card drag"); dragObject.transform.SetParent(fixtures.transform);
            var drag = dragObject.AddComponent<DecorCardDrag>(); drag.Definition = definition;
            var pointer = new PointerEventData(EventSystem.current)
            { button = PointerEventData.InputButton.Left, pressPosition = Vector2.zero, position = new Vector2(40,10), dragging = true };
            drag.OnBeginDrag(pointer);
            yield return Frames(3);
            Check(controller.IsPlacing && !controller.IsLoading, "An available prefab loads into a preview.");
            Check(DecorScene.Capture().Count == 0, "Unconfirmed preview is excluded from saved data.");
            Vector2 point = cam.WorldToScreenPoint(new Vector3(300, 0, 0));
            Check(controller.UpdatePreview(point), "Floor ray produces a valid placement.");
            pointer.position = point;
            drag.OnEndDrag(pointer);
            Check(!controller.IsPlacing && controller.Selected != null, "Library drag-release commits a valid preview.");
            yield return Frames(3);
            DecorInstance placed = controller.Selected;
            Check(placed != null && !placed.IsMissing, "Placed decor has editable geometry.");
            if (placed == null) yield break;
            placed.TryBounds(out Bounds size);
            Check(Mathf.Abs(NeospaceUnits.ToMm(size.size.x) - 200) < .1f, "Metre-authored art has correct 200 mm scale.");
            Check(Mathf.Abs(size.min.y) < .005f, "Floor item is seated on the support plane.");
            string id = placed.InstanceId;
            Check(controller.TryPick(cam.WorldToScreenPoint(size.center), out DecorInstance pick) && pick == placed, "Placed item can be ray-selected.");

            controller.RotateSelected(45f); yield return Frames(3);
            controller.ResizeSelected(1.1f); yield return Frames(3);
            Check(Mathf.Abs(placed.transform.localScale.x - 1.1f) < .001f, "Resize applies logical scale.");
            controller.SetTint(new Color(.2f, .4f, .6f)); yield return Frames(3);
            var tintBlock = new MaterialPropertyBlock();
            placed.Visual.GetComponentInChildren<Renderer>().GetPropertyBlock(tintBlock);
            Check(placed.Record.HasTint && tintBlock.GetColor("_BaseColor") == new Color(.2f,.4f,.6f), "Tint changes the selected visual and its saved state.");
            string saved = ConfigurationCodec.Encode(ConfigurationCapture.Capture(build));
            ConfigurationModel decoded = ConfigurationCodec.Decode(saved);
            Check(decoded.Decor.Count == 1 && decoded.Decor[0].InstanceId == id, "Same configuration includes stable decor identity.");
            bool finished = false, succeeded = false;
            restorer.Restore(decoded, report => { finished = true; succeeded = report.Succeeded; });
            yield return Until(() => finished, 120);
            yield return Frames(3);
            Check(finished && succeeded, "Existing restorer reopens the furnished configuration.");
            DecorRecord restored = DecorScene.Capture()[0];
            Check(DecorRecordCodec.Signature(decoded.Decor) == DecorRecordCodec.Signature(DecorScene.Capture()), "All transform/appearance/attachment fields survive close and reopen.");
            placed = Find(id); controller.Select(placed);
            Check(placed != null && !placed.IsMissing, "Restored decor is still editable.");

            Vector3 original = placed.transform.position;
            controller.MoveSelected(); yield return Frames(3);
            Check(controller.UpdatePreview(cam.WorldToScreenPoint(new Vector3(308, 0, 0))), "Move preview follows another surface point.");
            controller.CancelPlacement();
            Check(Vector3.Distance(placed.transform.position, original) < .001f, "Cancel move retains original pose.");
            controller.MoveSelected(); yield return Frames(3);
            controller.UpdatePreview(cam.WorldToScreenPoint(new Vector3(308, 0, 0)));
            Check(controller.CommitPlacement(), "Move commits through placement controls.");
            yield return Frames(3);
            Check(Vector3.Distance(placed.transform.position, original) > 5, "Move changed scene pose.");
            history.Undo(); yield return Frames(7);
            placed = Find(id);
            Check(placed != null && Vector3.Distance(placed.transform.position, original) < .001f, "Undo move restores original transform.");
            history.Redo(); yield return Frames(7);
            placed = Find(id); controller.Select(placed);
            Check(placed != null && Vector3.Distance(placed.transform.position, original) > 5, "Redo move restores edited transform.");

            controller.DuplicateSelected(); yield return Frames(3);
            controller.UpdatePreview(cam.WorldToScreenPoint(new Vector3(316, 0, 0)));
            Check(controller.CommitPlacement(), "Duplicate is confirmed on a new surface point.");
            yield return Frames(3);
            Check(DecorScene.Capture().Count == 2 && controller.Selected.InstanceId != id, "Duplicate gets a unique persistent id.");
            controller.DeleteSelected(); yield return Frames(3);
            Check(DecorScene.Capture().Count == 1, "Deletion is reflected in configuration capture.");
            history.Undo(); yield return Frames(7);
            Check(DecorScene.Capture().Count == 2, "Undo restores deleted decor.");
            history.Redo(); yield return Frames(7);
            Check(DecorScene.Capture().Count == 1, "Redo removes it again.");

            var unavailable = new DecorRecord { InstanceId = "missing-decor-test", AssetId = "future.asset", X = 42, Y = 1, Z = 3, VariantId = "unavailable-variant" };
            DecorScene.Create(unavailable);
            string withMissing = ConfigurationCodec.Encode(ConfigurationCapture.Capture(build));
            finished = false; succeeded = false;
            restorer.Restore(ConfigurationCodec.Decode(withMissing), report => { finished = true; succeeded = report.Succeeded; });
            yield return Until(() => finished, 120); yield return Frames(3);
            Check(finished && succeeded && Find("missing-decor-test").IsMissing, "Unavailable asset doesn't block reopening.");
            Check(Find("missing-decor-test").Record.VariantId == "unavailable-variant", "Unavailable appearance state is not discarded.");
            Check(ConfigurationCodec.Encode(ConfigurationCapture.Capture(build)) == withMissing, "Save after missing-asset load retains the original data.");

            DecorScene.Clear(); yield return Frames(2);
            var parent = DecorScene.Create(new DecorRecord { InstanceId = "parent", AssetId = definition.Id, X = 30 });
            var child = DecorScene.Create(new DecorRecord { InstanceId = "child", AssetId = definition.Id, X = 30, Y = .1f });
            yield return Frames(3);
            child.AttachTo(parent.transform);
            Vector3 childBefore = child.transform.position;
            parent.transform.position += Vector3.right * 4;
            yield return Frames(2);
            Check(Vector3.Distance(child.transform.position, childBefore + Vector3.right * 4) < .001f, "Surface attachment follows its decor parent.");
            Check(DecorSurface.WouldCycle(parent, child.transform), "Placing a parent on its child is rejected.");
            List<DecorRecord> attached = DecorScene.Capture();
            DecorScene.Restore(attached); yield return Frames(3);
            Check(Find("child").Record.ParentInstanceId == "parent", "Parent identity survives reconstruction.");

            // ---- Decor goes with the support it is attached to; the rectangle selects decor ----
            DecorScene.Clear(); yield return Frames(2);
            Check(marquee != null, "The marquee selection exists in the real scene.");
            Quaternion upright = Quaternion.Euler(build.v3RotationEuler);
            if (build.partDatabase != null && build.partDatabase.TryGet("V9", out var v9) && v9.overrideVPlacement)
                upright = Quaternion.Euler(v9.vRotationEuler);
            BuildController.BatchPlaceResult posts = build.PlacePartsBatch(new List<TemplatePartPose>
                { new TemplatePartPose("V9", new Vector3(300, 0, 0), upright, "decor-delete") },
                seatVerticalsOnFloor: true, validateOverlap: false);
            bool postPlaced = posts.Placed == 1 && posts.Instances != null && posts.Instances.Count == 1;
            Check(postPlaced, "A real V9 post places for the delete checks.");
            if (marquee != null && postPlaced)
            {
                marquee.cam = cam;
                Transform beam = posts.Instances[0].transform;
                yield return Frames(3);
                DecorInstance onBeam = DecorScene.Create(new DecorRecord { InstanceId = "on-beam", AssetId = definition.Id, X = 300, Y = .9f });
                DecorInstance onDecor = DecorScene.Create(new DecorRecord { InstanceId = "on-decor", AssetId = definition.Id, X = 300, Y = 1f });
                DecorScene.Create(new DecorRecord { InstanceId = "free-decor", AssetId = definition.Id, X = 306 });
                yield return Frames(3);
                onBeam.AttachTo(beam, Vector3.up);
                onDecor.AttachTo(onBeam.transform);
                DecorScene.NotifyChanged(); yield return Frames(3);
                Check(DecorScene.Capture().Count == 3 && Find("on-beam").Record.SurfaceId == DecorSurface.Identity(beam),
                    "Decor attached to a real beam carries the beam's surface identity.");

                // (a) Only the beam is selected: the decor on it and the decor on that decor go with it; free decor stays.
                marquee.ClearSelection();
                marquee.AddToSelection(beam.gameObject);
                Check(marquee.Selected.Count == 1 && marquee.SelectedDecor.Count == 0, "Adding the beam selects one part and no decor.");
                marquee.DeleteSelection(); yield return Frames(3);
                Check(beam == null && BeamCount(build) == 0, "Deleting the selected beam removes it.");
                Check(Find("on-beam") == null && Find("on-decor") == null && Find("free-decor") != null && DecorScene.Capture().Count == 1,
                    "Deleting a beam deletes the decor attached to it and the decor attached to that decor; free decor stays.");
                history.Undo(); yield return Frames(7);
                Check(BeamCount(build) == 1 && DecorScene.Capture().Count == 3, "Undo restores the beam together with its decor.");
                history.Redo(); yield return Frames(7);
                Check(BeamCount(build) == 0 && DecorScene.Capture().Count == 1, "Redo removes the beam and its decor again.");
                history.Undo(); yield return Frames(7);
                beam = BeamRoot(build);
                Check(beam != null && Find("on-beam") != null && Find("on-decor") != null && Find("free-decor") != null,
                    "Undo brings the beam and all decor back for the rectangle checks.");

                // (b) A rectangle over everything selects the beam and all three decor items; one delete, one undo.
                if (beam != null)
                {
                    Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
                    foreach (Renderer r in beam.GetComponentsInChildren<Renderer>()) ScreenBox(cam, r.bounds, ref min, ref max);
                    foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
                        if (!item.IsPreview && item.TryBounds(out Bounds itemBounds)) ScreenBox(cam, itemBounds, ref min, ref max);
                    marquee.SelectRect(min - Vector2.one * 8f, max + Vector2.one * 8f);
                    Check(marquee.Selected.Count == 1 && marquee.SelectedDecor.Count == 3,
                        $"A rectangle over beam and decor selects 1 part and 3 decor items (got {marquee.Selected.Count} and {marquee.SelectedDecor.Count}).");
                    marquee.DeleteSelection(); yield return Frames(3);
                    Check(BeamCount(build) == 0 && DecorScene.Capture().Count == 0,
                        "Deleting the rectangle selection removes the beam and every decor item in one step.");
                    history.Undo(); yield return Frames(7);
                    Check(BeamCount(build) == 1 && DecorScene.Capture().Count == 3, "One undo restores the beam and all three decor items.");
                }

                // (c) A rectangle over only the free decor selects and deletes just that item.
                DecorInstance loose = Find("free-decor");
                if (loose != null && loose.TryBounds(out Bounds looseBounds))
                {
                    Vector2 min = Vector2.positiveInfinity, max = Vector2.negativeInfinity;
                    ScreenBox(cam, looseBounds, ref min, ref max);
                    marquee.SelectRect(min - Vector2.one * 2f, max + Vector2.one * 2f);
                    Check(marquee.Selected.Count == 0 && marquee.SelectedDecor.Count == 1 && marquee.SelectedDecor[0] == loose,
                        $"A rectangle over free decor selects only that item (got {marquee.Selected.Count} parts and {marquee.SelectedDecor.Count} decor).");
                    marquee.DeleteSelection(); yield return Frames(3);
                    Check(Find("free-decor") == null && BeamCount(build) == 1 && DecorScene.Capture().Count == 2,
                        "Deleting a decor-only selection removes just that item.");
                    history.Undo(); yield return Frames(7);
                    Check(Find("free-decor") != null && DecorScene.Capture().Count == 3, "Undo restores the deleted decor item.");
                }
            }
        }
        finally
        {
            controller.CancelPlacement(); controller.Select(null);
            MarqueeSelectionController.CancelPending();
            if (marquee != null) marquee.cam = previousMarqueeCam;
            DecorScene.Clear();
            build.cam = previousCam;
            BuildHistory.Suspended = wasSuspended;
            Object.Destroy(fixtures); Object.Destroy(material);
            DecorLibrary.Reload();
        }
        bool cleanupDone = false;
        // Restore the scene through its normal transactional path for following suites.
        if (ownRestorer) restorer = build.gameObject.AddComponent<ConfigurationRestorer>();
        restorer.buildController = build; restorer.panelSlotManager = build.panelSlotManager;
        restorer.Restore(before, _ => cleanupDone = true);
        yield return Until(() => cleanupDone, 120);
        if (ownRestorer) Object.Destroy(restorer);
        Debug.Log("[Decor runtime] " + checks + " checks.");
    }

    static DecorInstance Find(string id)
    {
        foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!item.IsPreview && item.InstanceId == id) return item;
        return null;
    }
    /// <summary>Live placed beam roots (ghost previews excluded); the scene is empty of parts when the suite starts.</summary>
    static int BeamCount(BuildController build)
    {
        int count = 0;
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
            if (IsPlacedBeam(build, conn.transform.root)) count++;
        return count;
    }
    static Transform BeamRoot(BuildController build)
    {
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
            if (IsPlacedBeam(build, conn.transform.root)) return conn.transform.root;
        return null;
    }
    static bool IsPlacedBeam(BuildController build, Transform root) =>
        StructureClipboard.CleanPartId(root.name) != null && (build.ghostLayerMask.value & (1 << root.gameObject.layer)) == 0;
    /// <summary>Grow a screen rectangle to cover the projected corners of world bounds (corners behind the camera ignored).</summary>
    static void ScreenBox(Camera cam, Bounds bounds, ref Vector2 min, ref Vector2 max)
    {
        Vector3 c = bounds.center, e = bounds.extents;
        for (int i = 0; i < 8; i++)
        {
            Vector3 corner = c + new Vector3((i & 1) == 0 ? -e.x : e.x, (i & 2) == 0 ? -e.y : e.y, (i & 4) == 0 ? -e.z : e.z);
            Vector3 screen = cam.WorldToScreenPoint(corner);
            if (screen.z <= 0f) continue;
            min = Vector2.Min(min, screen); max = Vector2.Max(max, screen);
        }
    }
    static IEnumerator Frames(int count) { for (int i = 0; i < count; i++) yield return null; }
    static IEnumerator Until(Func<bool> done, int frames) { for (int i = 0; i < frames && !done(); i++) yield return null; }
}
#endif
