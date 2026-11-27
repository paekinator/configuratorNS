#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>Editor-only runtime verification, activated solely by the validation menu/request file.</summary>
public sealed class AIDemoRuntimeValidation : MonoBehaviour
{
    public const string ActiveKey = "AIDemoValidation.Active";
    public const string PendingKey = "AIDemoValidation.Pending";
    public const string RequestKey = "AIDemoValidation.Request";
    public const string ReportKey = "AIDemoValidation.Report";
    public const string OutputFolder = "Logs/ai-demo";

    [Serializable]
    public sealed class Request
    {
        public bool keepPlaying;
        public bool useSample;
    }

    [Serializable]
    public sealed class Report
    {
        public string runId, startedUtc, finishedUtc, status, source;
        public bool success, keepPlaying;
        public int pureChecks, runtimeChecks;
        public float elapsedSeconds;
        public string screenshotPath, viewportPath, configurationPath;
        public bool reopenedCodeExact;
        public bool repeatedReopenStable;
        public string imageCheckSource;
        public int imagePreviewWidth, imagePreviewHeight, imageBase64Length;
        public List<string> failures = new List<string>();
        public List<string> notes = new List<string>();
        public DesignBuildReport generated;
    }

    Request _request;
    Report _report;
    float _started;
    bool _finished;
    bool _previousRunInBackground;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap() => StartRequested();

    public static void StartRequested()
    {
        if (!Application.isPlaying || !SessionState.GetBool(PendingKey, false)) return;
        SessionState.SetBool(PendingKey, false);
        var host = new GameObject("AIDemoValidationRuntime").AddComponent<AIDemoRuntimeValidation>();
        host._request = JsonUtility.FromJson<Request>(SessionState.GetString(RequestKey, "{}")) ?? new Request();
        host._report = JsonUtility.FromJson<Report>(SessionState.GetString(ReportKey, "{}")) ?? new Report();
        host._started = Time.realtimeSinceStartup;
        host._previousRunInBackground = Application.runInBackground;
        Application.runInBackground = true;
        Application.logMessageReceived += host.OnLog;
        host.StartCoroutine(host.GuardedRun());
    }

    public static int RunPure(List<string> failures)
    {
        int checks = PartColorSelfTest.RunAll(out var colors); failures.AddRange(colors);
        checks += ConfigurationCodeSelfTest.RunAll(out var codes); failures.AddRange(codes);
        checks += CheckServiceWire(failures);
        void Check(bool pass, string label) { checks++; if (!pass) failures.Add("Design normalization: " + label); }
        bool Normalizes(DesignSpec value) => DesignSpecNormalizer.TryNormalize(value, out _, out _, new List<string>(), out _);

        DesignSpec sample = AIDesignGenerator.SampleBedroom();
        string before = JsonUtility.ToJson(sample);
        bool valid = DesignSpecNormalizer.TryNormalize(sample, out DesignSpec normalized, out var resolved,
            new List<string>(), out string error);
        Check(valid, "sample bedroom resolves to catalogue parts: " + error);
        Check(JsonUtility.ToJson(sample) == before, "normalizing a design leaves its input untouched");
        if (valid)
        {
            Check(resolved.Count == sample.objects.Length && normalized.objects.Length > 0, "every requested object resolves once");
            foreach (var item in resolved)
            {
                Check(Catalogue.IsValidH(item.widthSize) && Catalogue.IsValidH(item.depthSize) &&
                      Catalogue.IsValidV(item.postSize) && Catalogue.IsValidV(item.rearPostSize), item.spec.id + " uses valid beam sizes");
                bool rowsValid = item.rows.Length > 0;
                for (int i = 0; i < item.rows.Length; i++)
                    rowsValid &= item.rows[i] >= 0 && item.rows[i] < item.postSize && (i == 0 || item.rows[i] > item.rows[i - 1]);
                Check(rowsValid, item.spec.id + " uses distinct available connector rows");
                Check(item.spec.xMm % 88 == 0 && item.spec.zMm % 88 == 0 && item.spec.yawDegrees % 90 == 0,
                    item.spec.id + " has a catalogue-aligned position and rotation");
            }
        }
        Check(!Normalizes(null), "null design rejected");
        Check(!Normalizes(new DesignSpec()), "empty design rejected");
        DesignSpec Copy() => JsonUtility.FromJson<DesignSpec>(before);
        DesignSpec bad = Copy(); bad.schemaVersion = 99;
        Check(!Normalizes(bad), "unsupported schema rejected");
        bad = Copy(); bad.objects[0].kind = "arbitrary-script";
        Check(!Normalizes(bad), "unknown object kind rejected");
        bad = Copy(); bad.objects[0].widthMm = 0;
        Check(!Normalizes(bad), "invalid dimensions rejected");
        bad = Copy(); bad.objects[0].yawDegrees = float.NaN;
        Check(!Normalizes(bad), "non-finite rotation rejected");
        bad = Copy(); bad.objects[0].xMm = 29000;
        Check(!Normalizes(bad), "out-of-room placement rejected");
        if (sample.objects.Length > 1)
        {
            bad = Copy(); bad.objects[1].id = bad.objects[0].id;
            Check(!Normalizes(bad), "duplicate object ids rejected");
            bad = Copy(); bad.objects[1].xMm = bad.objects[0].xMm; bad.objects[1].zMm = bad.objects[0].zMm;
            Check(!Normalizes(bad), "overlapping objects rejected after catalogue sizing");
        }
        return checks;
    }

    static int CheckServiceWire(List<string> failures)
    {
        int checks = 0;
        void Check(bool pass, string label) { checks++; if (!pass) failures.Add("Service JSON: " + label); }
        var empty = new AIDemoService.ChatRequest
        {
            message = "Build a \"blue\" bed.\nKeep cream bedding.",
            currentDesign = null, currentDesignIsAuthoritative = true,
            currentStructure = "The scene is empty.", clearImage = true
        };
        string emptyWire = AIDemoService.SerializeRequest(empty);
        JObject emptyJson = JObject.Parse(emptyWire);
        Check(emptyJson["currentDesign"]?.Type == JTokenType.Null,
            "An empty scene sends JSON null, not an empty DesignSpec.");
        Check(emptyJson.Value<bool>("currentDesignIsAuthoritative") && emptyJson.Value<bool>("clearImage"),
            "Authoritative empty state and reference clearing remain explicit.");
        Check(emptyJson.Value<string>("message") == empty.message,
            "Prompt quotation marks and newlines survive the emitted wire JSON.");

        var detached = new AIDemoService.ChatRequest
        {
            message = "Make the headboard blue.", currentDesign = null,
            currentDesignIsAuthoritative = true,
            currentStructure = "Manual scene: 12 frames and 3 panels; saved design binding no longer matches."
        };
        JObject detachedJson = JObject.Parse(AIDemoService.SerializeRequest(detached));
        Check(detachedJson["currentDesign"]?.Type == JTokenType.Null && detachedJson.Value<bool>("currentDesignIsAuthoritative"),
            "A detached manual design cannot be mistaken for a generated design or stale history.");
        Check(detachedJson.Value<string>("currentStructure") == detached.currentStructure,
            "Detached manual scene context remains available to the service.");

        DesignSpec sample = AIDesignGenerator.SampleBedroom();
        var bound = new AIDemoService.ChatRequest
        {
            message = "Change only the headboard.", currentDesign = sample,
            currentDesignIsAuthoritative = true, conversationId = "11111111-1111-4111-8111-111111111111"
        };
        string boundWire = AIDemoService.SerializeRequest(bound);
        JObject boundJson = JObject.Parse(boundWire);
        Check(boundJson["currentDesign"]?["objects"] is JArray objects && objects.Count == sample.objects.Length,
            "An attached generated design retains every object in the actual request JSON.");
        var decoded = AIDemoService.DeserializeResponse<AIDemoService.ChatRequest>(boundWire);
        Check(decoded.currentDesign != null && JsonUtility.ToJson(decoded.currentDesign) == JsonUtility.ToJson(sample),
            "Attached design dimensions, colours and optional fields round-trip unchanged.");

        var manualSave = new AIDemoService.SaveRequest { code = "wire-test-only", name = "Manual design", design = null };
        JObject manualSaveJson = JObject.Parse(AIDemoService.SerializeRequest(manualSave));
        Check(manualSaveJson["design"]?.Type == JTokenType.Null,
            "Sharing a manual build sends a null optional DesignSpec.");
        var generatedSave = new AIDemoService.SaveRequest { code = "wire-test-only", name = sample.title, design = sample };
        JObject generatedSaveJson = JObject.Parse(AIDemoService.SerializeRequest(generatedSave));
        Check(generatedSaveJson["design"]?["objects"] is JArray savedObjects && savedObjects.Count == sample.objects.Length,
            "Sharing a generated build preserves its populated DesignSpec.");

        const string clarification = "{\"conversationId\":\"11111111-1111-4111-8111-111111111111\",\"message\":\"May I replace the manually edited scene?\",\"design\":null,\"usageUsd\":0.01,\"totalUsageUsd\":0.02}";
        var response = AIDemoService.DeserializeResponse<AIDemoService.ChatResponse>(clarification);
        Check(response != null && response.design == null && response.message.Contains("manually edited"),
            "A clarification response remains null so the app does not start a build.");
        var generatedResponse = AIDemoService.DeserializeResponse<AIDemoService.ChatResponse>(
            "{\"message\":\"Proposed design\",\"design\":" + JsonUtility.ToJson(sample) + "}");
        Check(generatedResponse?.design?.objects?.Length == sample.objects.Length,
            "A populated model response remains buildable after parsing.");

        Directory.CreateDirectory(OutputFolder);
        var evidence = new JObject
        {
            ["legacyEmptyRequest"] = JObject.Parse(JsonUtility.ToJson(empty)),
            ["emptyRequest"] = emptyJson, ["detachedRequest"] = detachedJson,
            ["boundRequest"] = boundJson, ["manualSave"] = manualSaveJson,
            ["generatedSave"] = generatedSaveJson, ["clarificationResponse"] = JObject.Parse(clarification)
        };
        File.WriteAllText(Path.Combine(OutputFolder, "wire-regression.json"), evidence.ToString());
        return checks;
    }

    IEnumerator GuardedRun()
    {
        var stack = new Stack<IEnumerator>(); stack.Push(Run());
        while (stack.Count > 0 && !_finished)
        {
            object next = null; bool moved = false; Exception failure = null;
            try { moved = stack.Peek().MoveNext(); if (moved) next = stack.Peek().Current; }
            catch (Exception error) { failure = error; }
            if (failure != null) { _report.failures.Add(failure.ToString()); break; }
            if (!moved) { (stack.Pop() as IDisposable)?.Dispose(); continue; }
            if (next is IEnumerator nested) stack.Push(nested);
            else yield return next;
        }
        foreach (IEnumerator enumerator in stack) (enumerator as IDisposable)?.Dispose();
        Finish();
    }

    IEnumerator Run()
    {
        yield return null; yield return null;
        var build = FindFirstObjectByType<BuildController>();
        var history = BuildHistory.Instance;
        Check(build != null && history != null, "Build controller and history are present in the live scene.");
        if (build == null || history == null) yield break;
        Check(!SpaceModeController.Active, "Validation starts in Design mode.");
        if (SpaceModeController.Active) yield break;
        Check(!history.IsRestoring && !BuildHistory.Suspended, "History is idle and enabled before generation.");
        if (history.IsRestoring || BuildHistory.Suspended) yield break;
        Phase("image-input");
        CheckImageInput();

        string original = ConfigurationCode.Encode(build);
        DesignSpec spec = AIDesignGenerator.SampleBedroom();
        string specFile = Path.Combine(OutputFolder, "request.json");
        if (!_request.useSample && File.Exists(specFile))
        {
            spec = JsonUtility.FromJson<DesignSpec>(File.ReadAllText(specFile));
            _report.source = Path.GetFullPath(specFile);
        }
        else _report.source = "AIDesignGenerator.SampleBedroom";
        var generator = FindFirstObjectByType<AIDesignGenerator>();
        if (generator == null) generator = gameObject.AddComponent<AIDesignGenerator>();
        Check(!generator.IsRunning, "Generator is idle before validation.");
        if (generator.IsRunning) yield break;

        Phase("generating");
        bool done = false;
        generator.Generate(spec, result => { _report.generated = result; done = true; });
        float deadline = Time.realtimeSinceStartup + 120f;
        while (!done && Time.realtimeSinceStartup < deadline) yield return null;
        Check(done && _report.generated != null, "Generation completes within 120 seconds.");
        if (!done || _report.generated == null) yield break;
        DesignBuildReport generated = _report.generated;
        Check(generated.success, "Generation succeeds: " + generated.message);
        if (!generated.success) yield break;
        yield return Settle(history);

        Phase("selection-colour");
        yield return CheckSelectedPanelColours();

        Check(generated.beamCount > 0 && generated.panelCount > 0, "Generated structure contains both frames and panels.");
        Check(!string.IsNullOrWhiteSpace(generated.configurationCode), "Generator returns a complete configuration code.");
        if (string.IsNullOrWhiteSpace(generated.configurationCode)) yield break;
        ConfigurationModel model = ConfigurationCodec.Decode(generated.configurationCode);
        Check(model.Beams.Count == generated.beamCount && model.Panels.Count == generated.panelCount,
            "Saved-code part counts match the generation report.");
        Check(ConfigurationCodec.Encode(model) == generated.configurationCode,
            "The generated code round-trips exactly, including custom RGB.");
        foreach (ColorGroupRecord group in model.ColorGroups)
            Check(FinishStyle.TryFindByCode(group.Swatch, out _), "Colour group " + group.Group + " resolves to a known or custom RGB material.");

        ConfigurationModel live = ConfigurationCapture.Capture(build);
        Check(live.Beams.Count == model.Beams.Count && live.Panels.Count == model.Panels.Count,
            "Live prefab counts match the complete generated model.");
        string generatedSnapshot = ConfigurationCodec.Encode(live);
        Check(ColorSignature(live) == ColorSignature(model), "Live materials retain the saved palettes, groups and per-part colours.");
        File.WriteAllText(Path.Combine(OutputFolder, "normalized-spec.json"), JsonUtility.ToJson(generated.normalizedSpec, true));
        _report.configurationPath = Path.GetFullPath(Path.Combine(OutputFolder, "configuration.txt"));
        File.WriteAllText(_report.configurationPath, generatedSnapshot);

        Phase("undo-redo");
        Check(history.CanUndo, "The generated design can be undone.");
        if (history.CanUndo)
        {
            history.Undo(); yield return Settle(history);
            Check(ConfigurationCode.Encode(build) == original, "One undo restores the exact previous design.");
            Check(history.CanRedo, "The generated design can be redone.");
            if (history.CanRedo)
            {
                history.Redo(); yield return Settle(history);
                Check(ConfigurationCode.Encode(build) == generatedSnapshot, "Redo restores the exact generated layout and RGB colours.");
            }
        }

        // Rejected specifications must never erase or partially alter the valid build.
        Phase("invalid-input-rollback");
        string beforeInvalid = ConfigurationCode.Encode(build);
        done = false; DesignBuildReport invalid = null;
        generator.Generate(new DesignSpec(), result => { invalid = result; done = true; });
        deadline = Time.realtimeSinceStartup + 10f;
        while (!done && Time.realtimeSinceStartup < deadline) yield return null;
        Check(done && invalid != null && !invalid.success, "An empty design is rejected clearly.");
        Check(ConfigurationCode.Encode(build) == beforeInvalid, "Rejected input leaves the current design unchanged.");

        Phase("save-reopen");
        string savedCode = ConfigurationCode.Encode(build);
        ConfigurationModel savedModel = ConfigurationCodec.Decode(savedCode);
        ConfigurationRestorer restorer = ConfigurationCode.GetOrCreateRestorer(build);
        ConfigurationRestorer.Report restoreReport = default;
        done = false;
        restorer.Restore(savedModel, result => { restoreReport = result; done = true; });
        deadline = Time.realtimeSinceStartup + 30f;
        while (!done && Time.realtimeSinceStartup < deadline) yield return null;
        Check(done && restoreReport.Succeeded, "Saved code reopens through the real restorer: " + restoreReport.Error);
        if (!done || !restoreReport.Succeeded) yield break;
        yield return Settle(history);
        ConfigurationModel reopened = ConfigurationCapture.Capture(build);
        string reopenedCode = ConfigurationCodec.Encode(reopened);
        _report.reopenedCodeExact = reopenedCode == savedCode;
        Check(reopened.Beams.Count == savedModel.Beams.Count && reopened.Panels.Count == savedModel.Panels.Count &&
              reopened.Decor.Count == savedModel.Decor.Count, "Reopening preserves every frame, panel and accessory.");
        Check(ColorSignature(reopened) == ColorSignature(savedModel), "Reopening preserves exact RGB values and colour groups.");
        Check(EquivalentStoredGeometry(savedModel, reopened), "Reopening preserves catalogue identities and geometry within the code's millimetre quantization.");
        Check(ConfigurationCodec.Encode(ConfigurationCodec.Decode(reopenedCode)) == reopenedCode, "Reopened design code remains byte-stable on encode/decode.");
        File.WriteAllText(Path.Combine(OutputFolder, "reopened-configuration.txt"), reopenedCode);
        if (!_report.reopenedCodeExact)
            _report.notes.Add("Live scene recapture changes some panel addresses within 1 mm after pose quantization; part counts, catalogue identities and RGB values are preserved.");

        done = false;
        restorer.Restore(ConfigurationCodec.Decode(reopenedCode), result => { restoreReport = result; done = true; });
        deadline = Time.realtimeSinceStartup + 30f;
        while (!done && Time.realtimeSinceStartup < deadline) yield return null;
        Check(done && restoreReport.Succeeded, "A previously reopened code loads again successfully.");
        if (!done || !restoreReport.Succeeded) yield break;
        yield return Settle(history);
        _report.repeatedReopenStable = ConfigurationCode.Encode(build) == reopenedCode;
        Check(_report.repeatedReopenStable, "Repeated code reopening causes no further geometry or colour drift.");

        Phase("screenshot");
        AIDesignGenerator.FrameDesign(generated.normalizedSpec);
        yield return null; yield return null;
        CaptureScreenshot(build);
    }

    static IEnumerator Settle(BuildHistory history)
    {
        yield return null; yield return null;
        float deadline = Time.realtimeSinceStartup + 20f;
        while (history != null && history.IsRestoring && Time.realtimeSinceStartup < deadline) yield return null;
        yield return new WaitForSecondsRealtime(0.6f);
    }

    IEnumerator CheckSelectedPanelColours()
    {
        PanelInstance panel = FindFirstObjectByType<PanelInstance>();
        Check(panel != null, "A live panel is available for selected-colour rendering checks.");
        if (panel == null) yield break;
        SelectableBeam selectable = panel.GetComponent<SelectableBeam>();
        if (selectable == null) selectable = panel.gameObject.AddComponent<SelectableBeam>();
        PartColor before = PartColorTag.PanelColorOf(panel.gameObject);
        Material previousHighlight = selectable.selectionMaterial;
        var highlight = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        highlight.SetColor("_BaseColor", Color.magenta);
        selectable.selectionMaterial = highlight;
        try
        {
            // Two consecutive edits catch a material snapshot that stays one
            // colour behind. Check the actual renderer immediately on deselect,
            // before a later frame or the finish controller's 0.35-second poll.
            foreach (string hex in new[] { "#365C82", "#D56D4B" })
            {
                selectable.SetSelected(true);
                int swatch = FinishStyle.CustomColorCode(hex);
                PartColorTag.SetPanelColor(panel.gameObject, PartColor.Of(swatch));
                Check(PanelWears(panel, highlight), "Changing a selected panel's RGB preserves its selection highlight.");
                selectable.SetSelected(false);
                Material expected = FinishStyle.PanelMaterialFor(swatch);
                Check(PanelWears(panel, expected), "Deselect immediately renders the current RGB " + hex + ", not the previous colour.");
                yield return new WaitForSecondsRealtime(0.45f);
                Check(PanelWears(panel, expected), "The rendered RGB " + hex + " remains correct after the finish retry poll.");
            }
        }
        finally
        {
            selectable.SetSelected(false);
            PartColorTag.SetPanelColor(panel.gameObject, before);
            FinishStyleController.RestylePanelNow(panel.gameObject);
            selectable.selectionMaterial = previousHighlight;
            Destroy(highlight);
        }
    }

    static bool PanelWears(PanelInstance panel, Material expected)
    {
        bool any = false;
        foreach (Renderer renderer in panel.GetComponentsInChildren<Renderer>(false))
            foreach (Material material in renderer.sharedMaterials)
            {
                any = true;
                if (material != expected) return false;
            }
        return any;
    }

    void CheckImageInput()
    {
        string source = Path.Combine(OutputFolder, "references/green-bedroom.jpg");
        if (File.Exists(source))
        {
            _report.imageCheckSource = Path.GetFullPath(source);
            RenderTexture previous = RenderTexture.active;
            bool loaded = AIImageInput.Load(source, out Texture2D preview, out string encoded, out string error);
            Check(loaded && preview != null, "The real reference photograph loads through AIImageInput.Load: " + error);
            Check(RenderTexture.active == previous, "Image loading restores the active render target.");
            if (loaded && preview != null)
            {
                try
                {
                    _report.imagePreviewWidth = preview.width;
                    _report.imagePreviewHeight = preview.height;
                    _report.imageBase64Length = encoded != null ? encoded.Length : 0;
                    Check(preview.width > 0 && preview.height > 0 && Math.Max(preview.width, preview.height) <= 1536,
                        "The image preview is bounded to 1536 pixels on its longest edge.");
                    byte[] jpg = Convert.FromBase64String(encoded);
                    Check(jpg.Length > 4 && jpg[0] == 255 && jpg[1] == 216, "Uploaded base64 contains a valid JPEG image header.");
                    var decoded = new Texture2D(2, 2, TextureFormat.RGB24, false);
                    try
                    {
                        Check(decoded.LoadImage(jpg) && decoded.width == preview.width && decoded.height == preview.height,
                            "The encoded image decodes to the same dimensions as its visible preview.");
                    }
                    finally { Destroy(decoded); }
                    File.WriteAllBytes(Path.Combine(OutputFolder, "reference-preview.jpg"), jpg);
                }
                finally { Destroy(preview); }
            }
        }
        else _report.notes.Add("Optional public image input fixture is absent; reference-photo checks were skipped.");

        string malformed = Path.Combine(OutputFolder, "invalid-image-test.png");
        File.WriteAllBytes(malformed, new byte[] { 1, 2, 3, 4 });
        bool badLoaded = AIImageInput.Load(malformed, out Texture2D badPreview, out string badEncoded, out string badError);
        Check(!badLoaded && badPreview == null && string.IsNullOrEmpty(badEncoded) && !string.IsNullOrWhiteSpace(badError),
            "Malformed image data is rejected before native decoding with a readable error.");
        if (badPreview != null) Destroy(badPreview);

        string oversized = Path.Combine(OutputFolder, "oversize-image-test.png");
        var header = new byte[24] { 137, 80, 78, 71, 13, 10, 26, 10, 0, 0, 0, 13,
            73, 72, 68, 82, 0, 0, 80, 0, 0, 0, 1, 0 }; // 20,480 × 256, header only
        File.WriteAllBytes(oversized, header);
        bool hugeLoaded = AIImageInput.Load(oversized, out Texture2D hugePreview, out _, out string hugeError);
        Check(!hugeLoaded && hugePreview == null && hugeError != null && hugeError.Contains("too large"),
            "Oversized declared dimensions are rejected before image allocation.");
        if (hugePreview != null) Destroy(hugePreview);
    }

    static string ColorSignature(ConfigurationModel model)
    {
        var rows = new List<string> { "palette:" + model.BasePanelSwatch + "," + model.BaseDressingSwatch };
        foreach (ColorGroupRecord group in model.ColorGroups) rows.Add("group:" + group.Group + ":" + group.Swatch + ":" + group.Name);
        foreach (PanelRecord panel in model.Panels) rows.Add("panel:" + panel.Color.Group + ":" + panel.Color.Swatch);
        foreach (BeamRecord beam in model.Beams)
            if (beam.Dressing != null)
                foreach (DressingColorEntry entry in beam.Dressing)
                    rows.Add("dressing:" + beam.PartCode + ":" + entry.Key + ":" + entry.Color.Group + ":" + entry.Color.Swatch);
        rows.Sort(StringComparer.Ordinal);
        return string.Join("\n", rows);
    }

    static bool EquivalentStoredGeometry(ConfigurationModel expected, ConfigurationModel actual)
    {
        if (expected.Beams.Count != actual.Beams.Count || expected.Panels.Count != actual.Panels.Count) return false;
        var remainingBeams = new List<BeamRecord>(actual.Beams);
        foreach (BeamRecord beam in expected.Beams)
        {
            int index = remainingBeams.FindIndex(other => beam.PartCode == other.PartCode && beam.OrientIndex == other.OrientIndex &&
                beam.EulerXDeci == other.EulerXDeci && beam.EulerYDeci == other.EulerYDeci && beam.EulerZDeci == other.EulerZDeci &&
                Math.Abs(beam.XMm - other.XMm) <= 1 && Math.Abs(beam.YMm - other.YMm) <= 1 && Math.Abs(beam.ZMm - other.ZMm) <= 1);
            if (index < 0) return false;
            remainingBeams.RemoveAt(index);
        }
        var remainingPanels = new List<PanelRecord>(actual.Panels);
        foreach (PanelRecord panel in expected.Panels)
        {
            int index = remainingPanels.FindIndex(other => panel.Axis == other.Axis && panel.SideMinus == other.SideMinus &&
                Math.Abs(panel.XMm - other.XMm) <= 1 && Math.Abs(panel.YMm - other.YMm) <= 1 && Math.Abs(panel.ZMm - other.ZMm) <= 1);
            if (index < 0) return false;
            remainingPanels.RemoveAt(index);
        }
        return true;
    }

    void CaptureScreenshot(BuildController build)
    {
        Camera camera = build.cam != null ? build.cam : Camera.main;
        Check(camera != null && StructureBounds.TryCompute(build, out _), "A camera and nonempty structure are available for the screenshot.");
        if (camera == null || !StructureBounds.TryCompute(build, out var bounds)) return;
        Texture2D texture = ThumbnailCapture.Framed(camera, bounds.WorldBounds, 1600, 1000);
        Check(texture != null, "The generated design renders to a screenshot.");
        if (texture == null) return;
        try
        {
            _report.screenshotPath = Path.GetFullPath(Path.Combine(OutputFolder, "design.png"));
            File.WriteAllBytes(_report.screenshotPath, texture.EncodeToPNG());
        }
        finally { Destroy(texture); }
        Texture2D viewport = ThumbnailCapture.Plain(camera, 1600, 1000);
        Check(viewport != null, "The normal navigable camera renders the generated design.");
        if (viewport == null) return;
        try
        {
            _report.viewportPath = Path.GetFullPath(Path.Combine(OutputFolder, "viewport.png"));
            File.WriteAllBytes(_report.viewportPath, viewport.EncodeToPNG());
        }
        finally { Destroy(viewport); }
    }

    void Check(bool pass, string message)
    {
        _report.runtimeChecks++;
        if (!pass) _report.failures.Add(message);
    }

    void Phase(string status) { _report.status = status; WriteReport(_report); }

    void OnLog(string message, string stack, LogType type)
    {
        if (type != LogType.Error && type != LogType.Exception && type != LogType.Assert) return;
        if (stack != null && stack.Contains("UnityEditor.Search.SearchDatabase") && !stack.Contains("Assets/Scripts/"))
            _report.notes.Add("Editor search diagnostic: " + message);
        else _report.failures.Add(message + "\n" + stack);
    }

    void Update()
    {
        if (_finished || _report == null || Time.realtimeSinceStartup - _started < 180f) return;
        _report.failures.Add("AI demo validation timed out after 180 seconds.");
        StopAllCoroutines(); Finish();
    }

    void Finish()
    {
        if (_finished) return;
        _finished = true;
        Application.logMessageReceived -= OnLog;
        Application.runInBackground = _previousRunInBackground;
        _report.success = _report.failures.Count == 0;
        _report.status = _report.success ? "passed" : "failed";
        _report.finishedUtc = DateTime.UtcNow.ToString("o");
        _report.elapsedSeconds = Time.realtimeSinceStartup - _started;
        WriteReport(_report);
        SessionState.SetBool(ActiveKey, false); SessionState.SetBool(PendingKey, false);
        Debug.Log($"AI demo validation: {_report.status}; {_report.pureChecks} pure + {_report.runtimeChecks} runtime checks, {_report.failures.Count} failures. {OutputFolder}/report.json");
        if (!_request.keepPlaying) EditorApplication.delayCall += EditorApplication.ExitPlaymode;
        else Destroy(this);
    }

    void OnDestroy() => Application.logMessageReceived -= OnLog;

    public static void WriteReport(Report report)
    {
        Directory.CreateDirectory(OutputFolder);
        File.WriteAllText(Path.Combine(OutputFolder, "report.json"), JsonUtility.ToJson(report, true));
        SessionState.SetString(ReportKey, JsonUtility.ToJson(report));
    }

    public static void WriteEarlyFailure(string error)
    {
        var report = new Report { runId = Guid.NewGuid().ToString("N"), startedUtc = DateTime.UtcNow.ToString("o"), status = "failed" };
        report.failures.Add(error); report.finishedUtc = DateTime.UtcNow.ToString("o");
        WriteReport(report);
        Debug.LogWarning("AI demo validation: " + error);
    }
}
#endif
