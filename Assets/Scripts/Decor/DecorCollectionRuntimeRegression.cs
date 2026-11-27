#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using Debug = UnityEngine.Debug;
using Object = UnityEngine.Object;

/// <summary>
/// Exercises actual authored art through the production catalogue, instance,
/// appearance and whole-configuration replay paths in the disposable workflow
/// scene. No PlayerPrefs, saved workspaces or user configuration files are read
/// or written. Editor measurements are observations, not device acceptance.
/// </summary>
public static class DecorCollectionRuntimeRegression
{
    [Serializable]
    sealed class ProbeReport
    {
        public string Context = "Unity Editor, actual workflow scene lighting; 30 authored decor items in a display fixture explicitly rendered by a disabled URP base camera into a 1600x1000 RenderTexture on every sample. Timings are CPU wall time of Camera.Render calls, including any driver waits; there is no explicit GPU-completion synchronization, so these are not GPU frame times or player FPS. Frame intervals include Editor work and pacing. UnityStats values are Editor-reported after explicit rendering and may include other Editor cameras. AvailableLod0Triangles describes the source workload; runtime LOD remains automatic. Not a standalone-player or target-mobile performance acceptance result.";
        public string UnityVersion, Device, GraphicsDevice, GraphicsApi;
        public int Width, Height, QualityLevel, SampleFrames, VisibleDecor;
        public int Checks, VariantChecks, MinimumDrawCalls, MaximumDrawCalls, MaximumTriangles;
        public double ColdCollectionLoadMs, FurnishedEncodeMs, FurnishedRestoreMs;
        public double MeanFrameIntervalMs, MedianFrameIntervalMs, Percentile95FrameIntervalMs;
        public double MeanRenderSubmissionCpuMs, MedianRenderSubmissionCpuMs, Percentile95RenderSubmissionCpuMs;
        public int ExplicitRenderCalls, DecorInsideCameraFrustum;
        public long AvailableLod0Triangles;
        public string ProofImage = "Logs/decor-collection-render-proof.png";
        public long ManagedBytes;
    }

    public static IEnumerator RunAll(Action<string> failure)
    {
        DecorLibrary.Reload();
        if (DecorLibrary.AvailableCount < DecorLibrary.RequiredInventoryCount)
        {
            Debug.Log("[Decor collection runtime] Deferred: " + DecorLibrary.AvailableCount +
                      "/94 assets are available. Full collection verification remains outstanding.");
            yield break;
        }

        int checks = 0, variantChecks = 0;
        void Check(bool pass, string label)
        {
            checks++;
            if (!pass) failure("Decor collection: " + label);
        }

        var build = Object.FindFirstObjectByType<BuildController>();
        var history = Object.FindFirstObjectByType<BuildHistory>();
        var mode = Object.FindFirstObjectByType<SpaceModeController>();
        if (build == null || history == null)
        {
            failure("Decor collection requires the loaded disposable workflow scene.");
            yield break;
        }
        if (SpaceModeController.Active && mode != null) mode.ExitSpaceMode();
        yield return Frames(2);

        bool wasSuspended = BuildHistory.Suspended;
        var controller = DecorController.Ensure();
        var restorer = ConfigurationCode.GetOrCreateRestorer(build);
        var definitions = new List<DecorAssetDefinition>();
        foreach (var entry in DecorLibrary.Entries)
            if (entry.ChecklistNumber >= 1 && entry.ChecklistNumber <= DecorLibrary.RequiredInventoryCount)
                definitions.Add(entry);
        definitions.Sort((left, right) => left.ChecklistNumber.CompareTo(right.ChecklistNumber));
        Check(definitions.Count == 94, "exactly 94 required inventory families are registered");

        var instances = new List<DecorInstance>();
        GameObject probeCameraObject = null;
        RenderTexture probeTarget = null;
        var canvasStates = new Dictionary<Canvas,bool>();
        Camera originalCamera = build.cam;
        bool originalCameraEnabled = originalCamera != null && originalCamera.enabled;
        var probe = new ProbeReport
        {
            UnityVersion = Application.unityVersion,
            Device = SystemInfo.deviceModel,
            GraphicsDevice = SystemInfo.graphicsDeviceName,
            GraphicsApi = SystemInfo.graphicsDeviceType.ToString(),
            Width = Screen.width, Height = Screen.height, QualityLevel = QualitySettings.GetQualityLevel()
        };
        BuildHistory.Suspended = false;
        history.ClearAll();
        yield return Frames(6);
        BuildHistory.Suspended = true;

        try
        {
            var watch = Stopwatch.StartNew();
            foreach (var definition in definitions)
            {
                string label = definition.ChecklistNumber + ": " + definition.Name;
                Check(ReferenceEquals(DecorLibrary.Find(definition.Id), definition), label + " resolves its permanent identifier");
                Check(definition.IsAvailable && definition.Thumbnail != null, label + " has its registered production thumbnail");
                GameObject prefab = null;
                yield return DecorLibrary.LoadPrefabAsync(definition.Id, value => prefab = value);
                Check(prefab != null, label + " loads its actual prefab through the library resolver");
                if (prefab == null) continue;

                int index = definition.ChecklistNumber - 1;
                var record = new DecorRecord
                {
                    InstanceId = "collection-runtime-" + definition.ChecklistNumber.ToString("D2"),
                    AssetId = definition.Id,
                    X = (index % 10) * 2f,
                    Y = 0f,
                    Z = (index / 10) * 2f
                };
                DecorInstance item = DecorScene.Create(record);
                instances.Add(item);
                yield return Until(() => item != null && !item.IsLoading, 120);
                Check(item != null && !item.IsMissing, label + " instantiates editable geometry");
                if (item == null || item.IsMissing) continue;

                Check(item.TryBounds(out Bounds bounds), label + " exposes renderable physical bounds");
                Vector3 measuredMm = DecorScene.ToMetres(bounds.size) * 1000f;
                Check(Approximately(measuredMm, definition.SizeMm, 2f, .015f),
                    label + " renders at its registered dimensions (measured " + measuredMm + ", expected " + definition.SizeMm + " mm)");
                Check(Mathf.Abs(NeospaceUnits.ToMm(bounds.min.y - item.transform.position.y)) <= 2f,
                    label + " rests on its bottom pivot");
                Check(HasPickingCollider(item), label + " exposes an active selection/placement collider");
                if (definition.ChecklistNumber == 18)
                {
                    Collider support=item.Visual.GetComponentInChildren<Collider>();
                    Check(DecorPlacementSocket.TryFind(support,"neospace.decor.flower-arrangement",out Vector3 insertion) &&
                        Vector3.Distance(insertion,item.transform.TransformPoint(DecorScene.FromMetres(0,.025f,0))) < .001f,
                        "vase insertion socket uses the same physical scale and instance transform as its contents");
                    Check(!DecorPlacementSocket.TryFind(support,"neospace.decor.laptop",out _),
                        "container insertion applies only to compatible contents");
                }
                Check(HasCompatibleMaterials(item), label + " has connected supported materials");
                Check((item.transform.localScale - Vector3.one).sqrMagnitude < .00001f,
                    label + " preserves logical scale separately from the project unit conversion");

                controller.Select(item);
                Check(controller.Selected == item, label + " is accepted by the existing selection controller");
                if (definition.Variants != null)
                {
                    foreach (var variant in definition.Variants)
                    {
                        if (variant == null) continue;
                        controller.SetVariant(variant.Id);
                        Check(item.Record.VariantId == variant.Id && AppearanceMatches(item, variant.Id),
                            label + " selects variant " + variant.Id + " with its mapped model/materials");
                        variantChecks++;
                        controller.SetVariant("");
                        Check(string.IsNullOrEmpty(item.Record.VariantId) && AppearanceMatches(item, ""),
                            label + " returns from " + variant.Id + " to the default model");
                    }
                    // Save one actual selectable appearance per family so replay
                    // must resolve a real variant, not just an empty identifier.
                    if (definition.Variants.Length > 0 && definition.Variants[0] != null)
                        controller.SetVariant(definition.Variants[0].Id);
                }
                controller.RotateSelected((index % 4) * 17f);
                if (definition.AllowResize) controller.ResizeSelected(1.075f);
                if (definition.SupportsColor) controller.SetTint(new Color(.71f,.79f,.83f,1f));
            }
            probe.ColdCollectionLoadMs = watch.Elapsed.TotalMilliseconds;
            controller.Select(null);
            Check(instances.Count == 94, "all 94 required families are present as separate editable instances");

            // A real attachment exercises stable parent ids and local coordinates
            // with a nontrivial transform in the same furnished save.
            DecorInstance book = Find("collection-runtime-01");
            DecorInstance mattress = Find("collection-runtime-87");
            if (book != null && mattress != null)
            {
                book.AttachTo(mattress.transform);
                Check(book.Record.ParentInstanceId == mattress.InstanceId,
                    "a production prop retains its decor surface attachment");
            }
            DecorScene.NotifyChanged();
            yield return Frames(2);

            watch.Restart();
            string furnished = ConfigurationCode.Encode(build);
            probe.FurnishedEncodeMs = watch.Elapsed.TotalMilliseconds;
            ConfigurationModel saved = ConfigurationCodec.Decode(furnished);
            Check(saved.Decor.Count == 94, "ordinary configuration data stores all 94 production props");
            string savedSignature = DecorRecordCodec.Signature(saved.Decor);
            DecorScene.Clear();
            yield return Frames(2);
            Check(DecorScene.Capture().Count == 0, "closing the fixture clears transient scene objects");

            bool done = false;
            ConfigurationRestorer.Report restoreReport = default;
            watch.Restart();
            restorer.Restore(saved, report => { restoreReport = report; done = true; });
            yield return Until(() => done, 300);
            yield return Until(AllLoaded, 300);
            probe.FurnishedRestoreMs = watch.Elapsed.TotalMilliseconds;
            Check(done && restoreReport.Succeeded && restoreReport.DecorUnavailable == 0,
                "the existing transactional restorer reopens the complete collection");
            Check(DecorRecordCodec.Signature(DecorScene.Capture()) == savedSignature,
                "all saved identities, transforms, scales, variants, tint and attachments survive reopening");

            foreach (var definition in definitions)
            {
                DecorInstance item = Find("collection-runtime-" + definition.ChecklistNumber.ToString("D2"));
                string label = definition.ChecklistNumber + ": " + definition.Name;
                Check(item != null && !item.IsMissing && HasPickingCollider(item), label + " remains an editable scene object after reopening");
                if (item == null || item.IsMissing) continue;
                Check(AppearanceMatches(item, item.Record.VariantId), label + " reconstructs its saved visible appearance");
                controller.Select(item);
                Quaternion previous = item.transform.rotation;
                controller.RotateSelected(11f);
                Check(Quaternion.Angle(previous,item.transform.rotation) > 10f, label + " accepts the existing rotation control after loading");
            }
            controller.Select(null);
            yield return Frames(2);
            string edited = ConfigurationCode.Encode(build);
            Check(edited != furnished && ConfigurationCodec.Decode(edited).Decor.Count == 94,
                "subsequent edits produce changed structured data through the same saving function");
            done = false;
            restorer.Restore(ConfigurationCodec.Decode(edited), report => { restoreReport = report; done = true; });
            yield return Until(() => done, 300);
            yield return Until(AllLoaded, 300);
            Check(done && restoreReport.Succeeded && ConfigurationCode.Encode(build) == edited,
                "edited production instances survive a second complete save and reopen");

            // Verify that loss of one future asset does not prevent the actual
            // collection from loading or silently remove the unsupported record.
            var withMissing = ConfigurationCodec.Decode(edited);
            withMissing.Decor.Add(new DecorRecord
            {
                InstanceId = "collection-runtime-unavailable",
                AssetId = "neospace.decor.validation-unavailable-art",
                X = -.4f, Y = .72f, Z = 1.15f, VariantId = "future-appearance"
            });
            done = false;
            restorer.Restore(withMissing, report => { restoreReport = report; done = true; });
            yield return Until(() => done, 300);
            yield return Until(AllLoaded, 300);
            var absent = Find("collection-runtime-unavailable");
            Check(done && restoreReport.Succeeded && restoreReport.DecorUnavailable == 1,
                "one unavailable asset does not block the furnished configuration");
            Check(absent != null && absent.IsMissing && absent.Record.VariantId == "future-appearance" && DecorScene.Capture().Count == 95,
                "the unsupported asset retains its complete record alongside all available geometry");

            // An Editor observation of real renderer workload. This deliberately
            // states its display-fixture context; measured frame intervals include
            // Editor overhead and frame pacing, and assert no hardware budget.
            int[] sampleNumbers = {1,2,3,4,5,8,11,17,18,19,20,21,22,23,24,25,26,27,28,33,34,35,36,38,39,43,48,88,90,92};
            var sample = new HashSet<int>(sampleNumbers);
            foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
                if (item.Definition == null || !sample.Contains(item.Definition.ChecklistNumber)) item.gameObject.SetActive(false);
            int displayed = 0;
            foreach (int number in sampleNumbers)
            {
                DecorInstance item = Find("collection-runtime-" + number.ToString("D2"));
                if (item == null || item.IsMissing) continue;
                item.AttachTo(null);
                item.transform.SetPositionAndRotation(DecorScene.FromMetres((displayed%6)*.82f,0,(displayed/6)*.85f),Quaternion.identity);
                item.transform.localScale = Vector3.one;
                displayed++;
            }
            probe.VisibleDecor = displayed;
            if (originalCamera != null && SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                probeCameraObject = new GameObject("Disposable decor collection performance camera");
                Camera probeCamera = probeCameraObject.AddComponent<Camera>();
                probeCamera.CopyFrom(originalCamera);
                // An enabled camera is not reliably scheduled by batch Play
                // Mode. Explicit rendering makes the measured work concrete.
                probeCamera.enabled = false;
                probeCamera.cullingMask = ~0;
                probeCamera.orthographic = false;
                probeCamera.fieldOfView = 48f;
                probeCamera.aspect = 1.6f;
                probeCamera.allowHDR = true;
                probeCamera.allowMSAA = true;
                probeCamera.nearClipPlane = .1f;
                probeCamera.farClipPlane = NeospaceUnits.Mm(30000);
                probeCamera.transform.position = DecorScene.FromMetres(5.8f,5.0f,-5.1f);
                probeCamera.transform.LookAt(DecorScene.FromMetres(2.05f,.18f,1.7f));
                var cameraData = probeCameraObject.AddComponent<UniversalAdditionalCameraData>();
                var sourceData = originalCamera.GetComponent<UniversalAdditionalCameraData>();
                if (sourceData != null) EditorUtility.CopySerialized(sourceData,cameraData);
                cameraData.renderType = CameraRenderType.Base;
                cameraData.cameraStack?.Clear();
                cameraData.renderShadows = true;
                probeTarget = new RenderTexture(1600,1000,24,RenderTextureFormat.ARGB32)
                { name = "Decor collection actual rendering probe", antiAliasing = 4 };
                probeTarget.Create();
                probeCamera.targetTexture = probeTarget;
                probe.Width = probeTarget.width;
                probe.Height = probeTarget.height;
                foreach (Canvas canvas in Object.FindObjectsByType<Canvas>(FindObjectsSortMode.None))
                { canvasStates[canvas]=canvas.enabled;canvas.enabled=false; }
                originalCamera.enabled = false;
                build.cam = probeCamera;
                Physics.SyncTransforms();
                Plane[] frustum = GeometryUtility.CalculateFrustumPlanes(probeCamera);
                foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
                {
                    if (item.IsMissing || item.IsPreview) continue;
                    if (item.TryBounds(out Bounds bounds) && GeometryUtility.TestPlanesAABB(frustum,bounds))
                        probe.DecorInsideCameraFrustum++;
                    probe.AvailableLod0Triangles += Lod0Triangles(item.Visual);
                }
                Check(probe.DecorInsideCameraFrustum == displayed && displayed == 30,
                    "all 30 actual authored props are inside the explicit rendering camera's frustum");
                // Warm pipeline/shader state using the very same explicit work
                // as the samples. No duplicate automatic camera is enabled.
                for (int warmup=0;warmup<15;warmup++)
                { probeCamera.Render();yield return null; }
                var intervals = new List<double>(180);
                var renderTimes = new List<double>(180);
                var renderWatch = new Stopwatch();
                double previousTime = Time.realtimeSinceStartupAsDouble;
                probe.MinimumDrawCalls = int.MaxValue;
                for (int frame = 0; frame < 180; frame++)
                {
                    yield return null;
                    renderWatch.Restart();
                    probeCamera.Render();
                    renderWatch.Stop();
                    renderTimes.Add(renderWatch.Elapsed.TotalMilliseconds);
                    probe.ExplicitRenderCalls++;
                    double now = Time.realtimeSinceStartupAsDouble;
                    intervals.Add((now-previousTime)*1000);
                    previousTime = now;
                    probe.MinimumDrawCalls = Math.Min(probe.MinimumDrawCalls,UnityStats.drawCalls);
                    probe.MaximumDrawCalls = Math.Max(probe.MaximumDrawCalls,UnityStats.drawCalls);
                    probe.MaximumTriangles = Math.Max(probe.MaximumTriangles,UnityStats.triangles);
                }
                intervals.Sort();
                double total = 0;
                foreach (double interval in intervals) total += interval;
                probe.SampleFrames = intervals.Count;
                probe.MeanFrameIntervalMs = total / intervals.Count;
                probe.MedianFrameIntervalMs = intervals[intervals.Count/2];
                probe.Percentile95FrameIntervalMs = intervals[(int)((intervals.Count-1)*.95)];
                renderTimes.Sort();
                double renderTotal = 0;
                foreach (double value in renderTimes) renderTotal += value;
                probe.MeanRenderSubmissionCpuMs = renderTotal / renderTimes.Count;
                probe.MedianRenderSubmissionCpuMs = renderTimes[renderTimes.Count/2];
                probe.Percentile95RenderSubmissionCpuMs = renderTimes[(int)((renderTimes.Count-1)*.95)];
                probe.ManagedBytes = GC.GetTotalMemory(false);
                // Synchronous readback is deliberately outside the timed loop.
                SaveRenderProof(probeTarget,probe.ProofImage);
                Check(probe.ExplicitRenderCalls == 180 && File.Exists(probe.ProofImage),
                    "180 explicit 1600 × 1000 renders completed and a rendered proof image was saved");
            }
            else Debug.Log("[Decor collection runtime] Editor rendering probe unavailable: the workflow has no camera or graphics device.");
        }
        finally
        {
            controller.CancelPlacement();
            controller.Select(null);
            // Clear also needs inactive production instances hidden by the probe.
            foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsInactive.Include,FindObjectsSortMode.None))
            {
                if (item.InstanceId == null || !item.InstanceId.StartsWith("collection-runtime-",StringComparison.Ordinal)) continue;
                item.gameObject.SetActive(false);
                Object.Destroy(item.gameObject);
            }
            DecorScene.Clear();
            build.cam = originalCamera;
            if (originalCamera != null) originalCamera.enabled = originalCameraEnabled;
            foreach (var pair in canvasStates) if (pair.Key != null) pair.Key.enabled=pair.Value;
            if (probeCameraObject != null)
            {
                probeCameraObject.GetComponent<Camera>().targetTexture=null;
                Object.Destroy(probeCameraObject);
            }
            if (probeTarget != null) { probeTarget.Release();Object.Destroy(probeTarget); }
            BuildHistory.Suspended = false;
        }
        yield return Frames(3);
        history.ClearAll();
        yield return Frames(6);
        BuildHistory.Suspended = wasSuspended;
        probe.Checks = checks;
        probe.VariantChecks = variantChecks;
        Directory.CreateDirectory("Logs");
        File.WriteAllText("Logs/decor-collection-runtime.json",JsonUtility.ToJson(probe,true));
        Debug.Log("[Decor collection runtime] " + checks + " checks; " + variantChecks +
                  " real variants; 94 inventory families. Editor probe: " + probe.VisibleDecor +
                  " items / " + probe.SampleFrames + " frames. See Logs/decor-collection-runtime.json; target devices remain separate acceptance work.");
    }

    static bool AppearanceMatches(DecorInstance item, string id)
    {
        if (item == null || item.Visual == null || item.Definition == null) return false;
        DecorAssetDefinition definition = item.Definition;
        DecorMaterialVariant variant = definition.FindVariant(id);
        string selected = variant != null && !string.IsNullOrEmpty(variant.ModelRoot) ? variant.ModelRoot : definition.DefaultModelRoot;
        if (!string.IsNullOrEmpty(definition.DefaultModelRoot))
        {
            Transform standard = item.Visual.transform.Find(definition.DefaultModelRoot);
            if (standard == null || standard.gameObject.activeSelf != (selected == definition.DefaultModelRoot)) return false;
            if (definition.Variants != null)
                foreach (var choice in definition.Variants)
                {
                    if (choice == null || string.IsNullOrEmpty(choice.ModelRoot)) continue;
                    Transform child = item.Visual.transform.Find(choice.ModelRoot);
                    if (child == null || child.gameObject.activeSelf != (choice.ModelRoot == selected)) return false;
                }
        }
        if (variant != null && variant.RendererMaterials != null)
            foreach (var assignment in variant.RendererMaterials)
            {
                if (assignment == null || assignment.Material == null) return false;
                Transform target = string.IsNullOrEmpty(assignment.RendererPath) ? item.Visual.transform : item.Visual.transform.Find(assignment.RendererPath);
                Renderer renderer = target != null ? target.GetComponent<Renderer>() : null;
                if (renderer == null || assignment.MaterialSlot < 0 || assignment.MaterialSlot >= renderer.sharedMaterials.Length ||
                    renderer.sharedMaterials[assignment.MaterialSlot] != assignment.Material) return false;
            }
        return item.TryBounds(out _) && HasPickingCollider(item);
    }

    static bool HasPickingCollider(DecorInstance item)
    {
        if (item == null || item.Visual == null) return false;
        foreach (Collider collider in item.Visual.GetComponentsInChildren<Collider>())
            if (collider.enabled && !collider.isTrigger) return true;
        return false;
    }

    static bool HasCompatibleMaterials(DecorInstance item)
    {
        if (item == null || item.Visual == null) return false;
        bool any = false;
        foreach (Renderer renderer in item.Visual.GetComponentsInChildren<Renderer>())
            foreach (Material material in renderer.sharedMaterials)
            {
                any = true;
                if (material == null || material.shader == null || !material.shader.isSupported || material.shader.name == "Hidden/InternalErrorShader") return false;
            }
        return any;
    }

    static bool Approximately(Vector3 a, Vector3 b, float absoluteTolerance, float relativeTolerance)
    {
        for (int axis=0;axis<3;axis++)
            if (Mathf.Abs(a[axis]-b[axis]) > Mathf.Max(absoluteTolerance,Mathf.Abs(b[axis])*relativeTolerance)) return false;
        return true;
    }

    static long Lod0Triangles(GameObject visual)
    {
        var renderers=new HashSet<Renderer>();
        foreach (LODGroup group in visual.GetComponentsInChildren<LODGroup>())
        {
            LOD[] lods=group.GetLODs();
            if (lods.Length>0)
                foreach (Renderer renderer in lods[0].renderers)
                    if (renderer != null) renderers.Add(renderer);
        }
        if (renderers.Count==0)
            foreach (Renderer renderer in visual.GetComponentsInChildren<Renderer>()) renderers.Add(renderer);
        long triangles=0;
        foreach (Renderer renderer in renderers)
        {
            var filter=renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            Mesh mesh=filter.sharedMesh;
            for (int submesh=0;submesh<mesh.subMeshCount;submesh++)
                if (mesh.GetTopology(submesh)==MeshTopology.Triangles) triangles+=(long)mesh.GetIndexCount(submesh)/3;
        }
        return triangles;
    }

    static void SaveRenderProof(RenderTexture target,string path)
    {
        RenderTexture previous=RenderTexture.active;
        Texture2D image=null;
        try
        {
            RenderTexture.active=target;
            image=new Texture2D(target.width,target.height,TextureFormat.RGB24,false);
            image.ReadPixels(new Rect(0,0,target.width,target.height),0,0);image.Apply();
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path,image.EncodeToPNG());
        }
        finally
        {
            RenderTexture.active=previous;
            if (image != null) Object.Destroy(image);
        }
    }

    static DecorInstance Find(string id)
    {
        foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!item.IsPreview && item.InstanceId == id) return item;
        return null;
    }

    static bool AllLoaded()
    {
        foreach (DecorInstance item in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
            if (!item.IsPreview && item.IsLoading) return false;
        return true;
    }

    static IEnumerator Frames(int count) { for (int i=0;i<count;i++) yield return null; }
    static IEnumerator Until(Func<bool> ready,int frames) { for (int i=0;i<frames && !ready();i++) yield return null; }
}
#endif
