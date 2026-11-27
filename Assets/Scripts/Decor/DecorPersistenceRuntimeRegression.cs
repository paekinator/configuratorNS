#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>Runs in the disposable real-scene validation fixture; never writes user saves or preferences.</summary>
public static class DecorPersistenceRuntimeRegression
{
    public static IEnumerator RunAll(Action<string> failure)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) failure("Decor persistence: " + label); }
        var mode = Object.FindFirstObjectByType<SpaceModeController>();
        var build = Object.FindFirstObjectByType<BuildController>();
        var history = Object.FindFirstObjectByType<BuildHistory>();
        if (mode == null || build == null || history == null || mode.interaction == null || mode.history == null)
        { failure("Decor persistence requires the loaded workflow scene."); yield break; }
        if (SpaceModeController.Active) mode.ExitSpaceMode();
        yield return Frames(2);
        history.ClearAll();
        yield return Frames(6);

        var original = new DecorRecord
        {
            InstanceId = "decor-runtime-build", AssetId = "unavailable/regression-only",
            X = 1.25f, Y = .125f, Z = -1.5f, ScaleX = 1.2f, ScaleY = .8f,
            RotationY = .38268343f, RotationW = .9238795f, VariantId = "retained-variant",
            MaterialId = "retained-material", HasTint = true, TintR = .3f, TintG = .6f, TintB = .9f
        };
        DecorScene.Create(original);
        DecorScene.NotifyChanged();
        yield return Frames(3);
        string saved = ConfigurationCode.Encode(build);
        Check(ConfigurationCodec.Decode(saved).Decor.Count == 1, "whole-scene save captures unavailable decor as structured data");
        DecorScene.Clear();
        yield return null;
        var restorer = ConfigurationCode.GetOrCreateRestorer(build);
        bool done = false;
        ConfigurationRestorer.Report report = default;
        restorer.Restore(ConfigurationCodec.Decode(saved), value => { report = value; done = true; });
        yield return Until(() => done, 60);
        Check(done && report.Succeeded && report.DecorUnavailable == 1, "missing decor art does not block configuration replay");
        Check(ConfigurationCode.Encode(build) == saved, "save, close and reopen retains the complete unknown record");
        DecorInstance buildDecor = Find(original.InstanceId);
        Check(buildDecor != null && buildDecor.Visual == null, "unknown assets retain editable metadata without substitute geometry");
        if (buildDecor == null) yield break;
        buildDecor.transform.position += Vector3.right * NeospaceUnits.Mm(123f);
        DecorScene.NotifyChanged();
        yield return Frames(3);
        string edited = ConfigurationCode.Encode(build);
        Check(edited != saved && Mathf.Abs(ConfigurationCodec.Decode(edited).Decor[0].X - 1.373f) < .00001f,
            "restored objects remain editable and new poses persist in physical metres");

        var impossible = ConfigurationCodec.Decode(edited);
        impossible.Panels.Add(new PanelRecord { XMm = 999999, YMm = 999999, ZMm = 999999, Axis = SlotAxis.PlusY });
        done = false;
        restorer.Restore(impossible, value => { report = value; done = true; });
        yield return Until(() => done, 60);
        Check(done && !report.Succeeded && Find(original.InstanceId) == buildDecor,
            "failed structure replacement rolls back the original decor objects");
        Check(ConfigurationCode.Encode(build) == edited,
            "failed structure replacement preserves the exact original decor state");

        var factory = Object.FindFirstObjectByType<PieceInstanceFactory>();
        Check(factory != null, "Space factory is available");

        // ---- A design saved from a module carries the decor attached to it ----
        // A real V9 post away from the origin, decor A on the post, decor B on
        // A, and free decor C elsewhere in the room. The module capture must
        // take A and B (moved to the module's own origin with the post) and
        // leave C behind.
        Quaternion upright = Quaternion.Euler(build.v3RotationEuler);
        if (build.partDatabase != null && build.partDatabase.TryGet("V9", out var v9Entry) && v9Entry.overrideVPlacement)
            upright = Quaternion.Euler(v9Entry.vRotationEuler);
        var postPlacement = build.PlacePartsBatch(new List<TemplatePartPose>
        {
            new TemplatePartPose("V9", new Vector3(NeospaceUnits.Mm(3 * 880f), 0f, 0f), upright, "decor-module-fixture")
        }, seatVerticalsOnFloor: true, validateOverlap: false);
        Transform moduleRoot = postPlacement.Placed == 1 && postPlacement.Instances != null && postPlacement.Instances.Count == 1
            ? postPlacement.Instances[0].transform.root : null;
        Check(moduleRoot != null, "a V9 post places away from the origin for the module capture");
        string moduleCode = null;
        DecorInstance decorA = null;
        var recordA = original.Clone(); recordA.InstanceId = "module-decor-a"; recordA.AssetId = AvailableAssetId() ?? original.AssetId;
        var recordB = original.Clone(); recordB.InstanceId = "module-decor-b";
        var recordC = original.Clone(); recordC.InstanceId = "module-decor-c"; recordC.X = -2.5f; recordC.Z = 2f;
        if (moduleRoot != null)
        {
            yield return Frames(2);
            Vector3 onPost = DecorScene.ToMetres(moduleRoot.position + Vector3.up * NeospaceUnits.Mm(900f));
            recordA.X = onPost.x; recordA.Y = onPost.y; recordA.Z = onPost.z;
            recordB.X = onPost.x; recordB.Y = onPost.y + .1f; recordB.Z = onPost.z;
            decorA = DecorScene.Create(recordA);
            decorA.AttachTo(moduleRoot, Vector3.up);
            DecorInstance decorB = DecorScene.Create(recordB);
            decorB.AttachTo(decorA.transform, Vector3.up);
            DecorScene.Create(recordC);
            DecorScene.NotifyChanged();
            yield return Frames(3);
            // Real art loads asynchronously; let it land before the post is
            // hidden for staging below, which would stop the load.
            yield return Until(() => !decorA.IsLoading, 120);

            List<DecorRecord> live = DecorScene.Capture();
            DecorRecord liveA = live.Find(r => r.InstanceId == recordA.InstanceId);
            ModuleSolver.Module module = ModuleSolver.FindAll(build).Find(m => m.Frames.Contains(moduleRoot));
            Check(module != null && liveA != null && !string.IsNullOrEmpty(liveA.SurfaceId),
                "the placed post forms a module and its decor is attached to it by a beam locator");
            if (module != null && liveA != null)
            {
                // The shift MoveToOwnOrigin applies: the module's minimum X/Z
                // floored to the 88 mm lattice.
                int minX = int.MaxValue, minZ = int.MaxValue;
                foreach (Transform frame in module.Frames)
                { minX = Mathf.Min(minX, Mm(frame.position.x)); minZ = Mathf.Min(minZ, Mm(frame.position.z)); }
                foreach (PanelInstance panel in module.Panels)
                { minX = Mathf.Min(minX, Mm(panel.transform.position.x)); minZ = Mathf.Min(minZ, Mm(panel.transform.position.z)); }
                int shiftX = ConfigurationCapture.ModuleFloor(minX), shiftZ = ConfigurationCapture.ModuleFloor(minZ);
                Check(shiftX != 0, "the fixture post stands off the origin so the module shift is exercised");

                ConfigurationModel captured = ConfigurationCapture.Capture(build, module);
                Check(captured.Decor.Count == 2 &&
                      captured.Decor.Exists(r => r.InstanceId == recordA.InstanceId) &&
                      captured.Decor.Exists(r => r.InstanceId == recordB.InstanceId),
                    "a module capture carries the decor on its frames and the decor stacked on that, and leaves free decor behind");
                Check(captured.Beams.Count == module.Frames.Count && captured.Beams.Count == 1 &&
                      captured.Beams[0].XMm == Mm(moduleRoot.position.x) - shiftX &&
                      captured.Beams[0].ZMm == Mm(moduleRoot.position.z) - shiftZ,
                    "the captured post is measured from the module's own origin");
                DecorRecord capturedA = captured.Decor.Find(r => r.InstanceId == recordA.InstanceId);
                DecorRecord capturedB = captured.Decor.Find(r => r.InstanceId == recordB.InstanceId);
                Check(capturedA != null &&
                      Mathf.Abs(capturedA.X - (liveA.X - shiftX / 1000f)) < .00001f &&
                      Mathf.Abs(capturedA.Z - (liveA.Z - shiftZ / 1000f)) < .00001f &&
                      capturedA.Y == liveA.Y && capturedA.LocalY == liveA.LocalY,
                    "module decor moves by exactly the structure's shift, height and local pose untouched");
                Check(capturedA != null && capturedA.SurfaceId == DecorSurface.ShiftIdentity(liveA.SurfaceId, -shiftX, -shiftZ),
                    "the decor's beam locator names the post at its normalised position");
                Check(capturedB != null && capturedB.ParentInstanceId == recordA.InstanceId,
                    "stacked decor keeps its parent chain through a module capture");
                moduleCode = ConfigurationCode.Encode(captured);
                Check(DecorRecordCodec.Signature(ConfigurationCodec.Decode(moduleCode).Decor) == DecorRecordCodec.Signature(captured.Decor),
                    "module decor survives the design code round trip");
            }
        }

        // ---- Staging a master in Design keeps the live build ----
        // The restorer replaces whatever is active; the factory must shelter
        // the live design for the few frames the staging takes.
        if (factory != null && moduleCode != null && moduleRoot != null)
        {
            int beamsBefore = LiveBeamCount(build);
            GameObject designMaster = null; done = false;
            factory.GetMaster("design-staging", moduleCode, value => { designMaster = value; done = true; });
            yield return Until(() => done, 100);
            Check(done && designMaster != null, "a master stages from a module code while Design is live");
            Check(moduleRoot != null && moduleRoot.gameObject.activeInHierarchy,
                "staging a master in Design keeps the live post");
            Check(!BuildHistory.Suspended, "staging a master in Design hands piece history back");
            Check(LiveBeamCount(build) == beamsBefore, "staging a master in Design neither destroys nor adds live beams");
            Check(decorA != null && Find(recordA.InstanceId) == decorA && decorA.gameObject.activeInHierarchy,
                "staging a master in Design keeps the live decor");
        }

        mode.EnterSpaceMode();
        yield return Until(() => SpaceModeController.Active, 30);
        Check(!buildDecor.gameObject.activeInHierarchy && DecorScene.Capture().Count == 0,
            "entering Space hides Build decor without leaking it into Space saves");
        var roomRecord = original.Clone(); roomRecord.InstanceId = "decor-runtime-space"; roomRecord.X = -.45f;
        DecorInstance roomDecor = DecorScene.Create(roomRecord);
        DecorScene.NotifyChanged();
        string roomCode = SpaceCodec.Encode(mode.interaction.CurrentStates());
        Check(SpaceHistory.DecorOf(SpaceCodec.Decode(roomCode)).Count == 1, "decor-only Space saves use the ordinary Space code");
        mode.ExitSpaceMode();
        yield return Frames(2);
        Check(Find(original.InstanceId) == buildDecor && !roomDecor.gameObject.activeInHierarchy,
            "returning to Build restores its furnishings and keeps Space furnishings separately");
        mode.EnterSpaceMode();
        yield return Until(() => SpaceModeController.Active, 30);
        Check(Find(roomRecord.InstanceId) == roomDecor && SpaceCodec.Encode(mode.interaction.CurrentStates()) == roomCode,
            "a round trip between modes preserves exact Space decor");

        if (factory != null)
        {
            var pieceModel = new ConfigurationModel();
            PartRegistry.TryGetCode("V9", out int partCode);
            pieceModel.Beams.Add(new BeamRecord { PartCode = partCode, OrientIndex = 0 });
            var embedded = original.Clone(); embedded.InstanceId = "embedded-parent"; embedded.X = .15f; embedded.Y = .3f; embedded.Z = .08f;
            var child = original.Clone(); child.InstanceId = "embedded-child"; child.ParentInstanceId = embedded.InstanceId;
            child.LocalY = .05f; child.X = embedded.X; child.Y = embedded.Y + .05f; child.Z = embedded.Z;
            pieceModel.Decor.Add(child); pieceModel.Decor.Add(embedded);
            string pieceCode = ConfigurationCodec.Encode(pieceModel);
            GameObject master = null; done = false;
            factory.GetMaster("decor-runtime-fixture", pieceCode, value => { master = value; done = true; });
            yield return Until(() => done, 100);
            Check(done && master != null && Find(roomRecord.InstanceId) == roomDecor,
                "building a structural master leaves existing Space decor untouched");
            if (master != null)
            {
                SpaceInstance placed = factory.CreateInstance(master, "decor-runtime-fixture", "Fixture", pieceCode, 0f, Vector3.zero, 90f);
                List<DecorRecord> beforeMove = DecorScene.Capture();
                DecorRecord attached = beforeMove.Find(r => r.ParentInstanceId == placed.instanceId);
                Check(attached != null && beforeMove.Count == 3, "furnished blocks create independent decor with remapped stable ids");
                placed.transform.position += Vector3.right * NeospaceUnits.Mm(880f);
                yield return Frames(2);
                DecorRecord afterMove = DecorScene.Capture().Find(r => attached != null && r.InstanceId == attached.InstanceId);
                Check(afterMove != null && Mathf.Abs(afterMove.X - attached.X - .88f) < .00001f,
                    "embedded furnishings follow their block after placement");
                SpaceInstance duplicate = factory.CreateInstance(master, "decor-runtime-fixture", "Duplicate", pieceCode, 0f,
                    Vector3.right * NeospaceUnits.Mm(1760f), 90f, createDecor: false);
                PieceInstanceFactory.DuplicateAttachedDecor(placed, duplicate);
                List<DecorRecord> duplicated = DecorScene.Capture();
                Check(duplicated.Count == 5 && duplicated.Exists(r => r.ParentInstanceId == duplicate.instanceId),
                    "block duplication copies editable attached decor and nested child ids");
                Object.Destroy(placed.gameObject); Object.Destroy(duplicate.gameObject);
            }
        }

        // ---- The design saved above brings its decor into Space ----
        // Placement, move, duplicate, the "Decor off" view toggle and delete
        // with undo, all against the module code captured in Design. The
        // instances are registered with the interaction controller (as the
        // placement click does) so history and delete see them; the room
        // rebuild below clears them again.
        if (factory != null && moduleCode != null)
        {
            GameObject moduleMaster = null; done = false;
            factory.GetMaster("decor-module-fixture", moduleCode, value => { moduleMaster = value; done = true; });
            yield return Until(() => done, 100);
            Check(done && moduleMaster != null, "the furnished module code stages a Space master");
            if (moduleMaster != null)
            {
                try
                {
                    var instances = (List<SpaceInstance>)mode.interaction.Instances;
                    int decorBefore = DecorScene.Capture().Count;
                    SpaceInstance furnished = factory.CreateInstance(moduleMaster, "decor-module-fixture", "Furnished", moduleCode, 0f, Vector3.zero, 0f);
                    furnished.transform.SetParent(mode.interaction.transform, true);
                    instances.Add(furnished);
                    List<DecorRecord> withDecor = DecorScene.Capture();
                    DecorRecord top = withDecor.Find(r => r.ParentInstanceId == furnished.instanceId);
                    DecorRecord nested = top != null ? withDecor.Find(r => r.ParentInstanceId == top.InstanceId) : null;
                    Check(withDecor.Count == decorBefore + 2 && top != null && nested != null,
                        "placing a furnished design spawns its decor on the piece, with the stacked item parented to the top one");

                    furnished.transform.position += Vector3.right * NeospaceUnits.Mm(880f);
                    yield return Frames(2);
                    DecorRecord movedTop = DecorScene.Capture().Find(r => top != null && r.InstanceId == top.InstanceId);
                    Check(movedTop != null && Mathf.Abs(movedTop.X - top.X - .88f) < .00001f,
                        "a furnished design's decor follows it when it is moved");

                    SpaceInstance twin = factory.CreateInstance(moduleMaster, "decor-module-fixture", "Twin", moduleCode, 0f,
                        Vector3.right * NeospaceUnits.Mm(2640f), 0f, createDecor: false);
                    twin.transform.SetParent(mode.interaction.transform, true);
                    instances.Add(twin);
                    PieceInstanceFactory.DuplicateAttachedDecor(furnished, twin);
                    List<DecorRecord> twinned = DecorScene.Capture();
                    DecorRecord twinTop = twinned.Find(r => r.ParentInstanceId == twin.instanceId);
                    Check(twinned.Count == decorBefore + 4 && twinTop != null && top != null && twinTop.InstanceId != top.InstanceId,
                        "duplicating a furnished design copies its decor under fresh ids");

                    // Decor off / on is a view state: nothing captured changes.
                    yield return Until(() => !AnyLoading(), 120);
                    mode.history.Record(mode.interaction.CurrentStates());
                    string codeBefore = SpaceCodec.Encode(mode.interaction.CurrentStates());
                    int countBefore = DecorScene.Capture().Count;
                    var rendererStates = new Dictionary<Renderer, bool>();
                    foreach (DecorInstance decor in NonPreview())
                        if (decor.Visual != null)
                            foreach (Renderer renderer in decor.Visual.GetComponentsInChildren<Renderer>(true))
                                rendererStates[renderer] = renderer.enabled;
                    SpaceDecorVisibility.Set(false);
                    bool allHidden = true;
                    foreach (DecorInstance decor in NonPreview())
                        allHidden &= decor.Hidden && NoVisibleParts(decor);
                    Check(allHidden, "Decor off hides every Space decor item: no renderer or collider stays on");
                    Check(DecorScene.Capture().Count == countBefore && SpaceCodec.Encode(mode.interaction.CurrentStates()) == codeBefore,
                        "Decor off changes neither the decor capture nor the space code");
                    DecorInstance topInstance = top != null ? Find(top.InstanceId) : null;
                    Camera cam = build.cam != null ? build.cam : Camera.main;
                    if (topInstance != null && cam != null)
                    {
                        Vector3 screen = cam.WorldToScreenPoint(topInstance.transform.position);
                        Check(!DecorController.Ensure().TryPick(new Vector2(screen.x, screen.y), out _),
                            "hidden decor cannot be picked");
                    }
                    SpaceInstance late = factory.CreateInstance(moduleMaster, "decor-module-fixture", "Late", moduleCode, 0f,
                        Vector3.forward * NeospaceUnits.Mm(2640f), 0f);
                    late.transform.SetParent(mode.interaction.transform, true);
                    instances.Add(late);
                    DecorRecord lateTop = DecorScene.Capture().Find(r => r.ParentInstanceId == late.instanceId);
                    DecorInstance lateInstance = lateTop != null ? Find(lateTop.InstanceId) : null;
                    Check(lateInstance != null && lateInstance.Hidden,
                        "a design placed while Decor is off arrives with its decor hidden");
                    SpaceDecorVisibility.Set(true);
                    bool allShown = true;
                    foreach (DecorInstance decor in NonPreview())
                        allShown &= !decor.Hidden;
                    foreach (KeyValuePair<Renderer, bool> pair in rendererStates)
                        if (pair.Key != null)
                            allShown &= pair.Key.enabled == pair.Value;
                    Check(allShown, "Decor on brings every renderer back exactly as it was");

                    // Deleting a placed design deletes the decor that came with it; undo brings both back.
                    mode.history.Record(mode.interaction.CurrentStates());
                    int instancesBefore = mode.interaction.InstanceCount;
                    int decorCount = DecorScene.Capture().Count;
                    string furnishedId = furnished.instanceId;
                    ((List<SpaceInstance>)mode.interaction.Selected).Add(furnished);
                    mode.interaction.DeleteSelection();
                    yield return null;
                    List<DecorRecord> afterDelete = DecorScene.Capture();
                    Check(mode.interaction.InstanceCount == instancesBefore - 1 && afterDelete.Count == decorCount - 2 &&
                          !afterDelete.Exists(r => r.ParentInstanceId == furnishedId ||
                                                   (top != null && r.InstanceId == top.InstanceId) ||
                                                   (nested != null && r.InstanceId == nested.InstanceId)),
                        "deleting a placed design deletes the decor that came with it");
                    List<SpaceHistory.InstanceState> restored = mode.history.Undo();
                    if (restored != null) mode.interaction.RebuildFromStates(restored);
                    yield return Frames(3);
                    List<DecorRecord> afterUndo = DecorScene.Capture();
                    Check(restored != null && mode.interaction.InstanceCount == instancesBefore &&
                          afterUndo.Count == decorCount && afterUndo.Exists(r => r.ParentInstanceId == furnishedId),
                        "undo brings a deleted design back together with its decor");
                }
                finally
                {
                    SpaceDecorVisibility.Set(true);
                }
            }
        }

        mode.interaction.RebuildFromStates(SpaceCodec.Decode(roomCode));
        yield return Frames(3);
        mode.history.ResetBaseline(mode.interaction.CurrentStates());
        mode.SpaceClear();
        yield return Frames(2);
        Check(DecorScene.Capture().Count == 0, "Clear Space removes a decor-only scene");
        List<SpaceHistory.InstanceState> undone = mode.history.Undo();
        Check(undone != null && SpaceHistory.DecorOf(undone).Count == 1, "Space undo contains its full decor record");
        if (undone != null) mode.interaction.RebuildFromStates(undone);
        yield return Frames(2);
        Check(SpaceCodec.Encode(mode.interaction.CurrentStates()) == roomCode, "Space undo restores exact editable decor");
        var redone = mode.history.Redo();
        if (redone != null) mode.interaction.RebuildFromStates(redone);
        yield return Frames(2);
        Check(redone != null && DecorScene.Capture().Count == 0, "Space redo reapplies decor deletion");
        mode.ExitSpaceMode();
        yield return Frames(2);
        history.ClearAll();
        yield return Frames(5);
        Debug.Log($"Decor persistence runtime regression: {checks} checks executed.");
    }

    static DecorInstance Find(string id)
    {
        foreach (DecorInstance instance in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (instance.InstanceId == id && !instance.IsPreview) return instance;
        return null;
    }
    static List<DecorInstance> NonPreview()
    {
        var result = new List<DecorInstance>();
        foreach (DecorInstance instance in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!instance.IsPreview) result.Add(instance);
        return result;
    }
    static bool AnyLoading()
    {
        foreach (DecorInstance instance in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (instance.IsLoading) return true;
        return false;
    }
    /// <summary>True when nothing under the item's Visual draws or blocks a ray (trivially so without art).</summary>
    static bool NoVisibleParts(DecorInstance instance)
    {
        if (instance.Visual == null) return true;
        foreach (Renderer renderer in instance.Visual.GetComponentsInChildren<Renderer>(true))
            if (renderer.enabled) return false;
        foreach (Collider collider in instance.Visual.GetComponentsInChildren<Collider>(true))
            if (collider.enabled) return false;
        return true;
    }
    /// <summary>A catalogue asset with real art, so the renderer checks are exercised; null when none is installed.</summary>
    static string AvailableAssetId()
    {
        foreach (DecorAssetDefinition entry in DecorLibrary.Entries)
            if (entry != null && entry.IsAvailable) return entry.Id;
        return null;
    }
    static int LiveBeamCount(BuildController build)
    {
        var roots = new HashSet<Transform>();
        int ghostMask = build != null ? build.ghostLayerMask.value : 0;
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
        {
            Transform root = conn.transform.root;
            if ((ghostMask & (1 << root.gameObject.layer)) == 0 && StructureClipboard.CleanPartId(root.name) != null)
                roots.Add(root);
        }
        return roots.Count;
    }
    static int Mm(float worldUnits) => Mathf.RoundToInt(NeospaceUnits.ToMm(worldUnits));
    static IEnumerator Frames(int count) { for (int i = 0; i < count; i++) yield return null; }
    static IEnumerator Until(Func<bool> ready, int frames)
    { for (int i = 0; i < frames && !ready(); i++) yield return null; }
}
#endif
