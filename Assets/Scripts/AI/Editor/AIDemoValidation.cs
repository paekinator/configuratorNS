#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Explicit opt-in validation of the currently open configurator scene.
/// Never opens, saves, clears or replaces an edit-mode scene. A request may be
/// an empty Temp/ai-demo-validation.request file or JSON {"keepPlaying":true}.
/// Optional Logs/ai-demo/request.json contains a DesignSpec; useSample ignores it.
/// </summary>
[InitializeOnLoad]
public static class AIDemoValidation
{
    const string TriggerPath = "Temp/ai-demo-validation.request";
    static double _nextPoll;

    static AIDemoValidation()
    {
        EditorApplication.update += Poll;
        EditorApplication.playModeStateChanged += PlayModeChanged;
    }

    [MenuItem("Tools/Configurator/AI demo/Validate")]
    public static void Validate() => Begin(new AIDemoRuntimeValidation.Request());

    static void Poll()
    {
        if (EditorApplication.timeSinceStartup < _nextPoll) return;
        _nextPoll = EditorApplication.timeSinceStartup + 1;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating ||
            SessionState.GetBool(AIDemoRuntimeValidation.ActiveKey, false) || !File.Exists(TriggerPath)) return;
        try
        {
            string json = File.ReadAllText(TriggerPath);
            var request = string.IsNullOrWhiteSpace(json) ? new AIDemoRuntimeValidation.Request()
                : JsonUtility.FromJson<AIDemoRuntimeValidation.Request>(json);
            if (request == null) throw new InvalidOperationException("The validation request is empty or invalid.");
            File.Delete(TriggerPath); // This exact, explicitly supplied trigger only.
            Begin(request);
        }
        catch (IOException) { /* The writer may still have the request file open. Try next tick. */ }
        catch (Exception error)
        {
            File.Delete(TriggerPath);
            AIDemoRuntimeValidation.WriteEarlyFailure("Validation request: " + error.Message);
        }
    }

    static void Begin(AIDemoRuntimeValidation.Request request)
    {
        if (SessionState.GetBool(AIDemoRuntimeValidation.ActiveKey, false)) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            AIDemoRuntimeValidation.WriteEarlyFailure("Wait for Unity to finish compiling, then request validation again.");
            return;
        }
        var build = UnityEngine.Object.FindFirstObjectByType<BuildController>();
        if (build == null || !build.gameObject.scene.IsValid() || !build.gameObject.scene.isLoaded)
        {
            AIDemoRuntimeValidation.WriteEarlyFailure("Open ConfiguratorScene before validation. The current edit scene was left untouched.");
            return;
        }
        var report = new AIDemoRuntimeValidation.Report
        {
            runId = Guid.NewGuid().ToString("N"), startedUtc = DateTime.UtcNow.ToString("o"),
            status = "pure-checks", keepPlaying = request.keepPlaying
        };
        try
        {
            report.pureChecks = AIDemoRuntimeValidation.RunPure(report.failures);
            if (report.failures.Count > 0)
            {
                report.status = "failed";
                AIDemoRuntimeValidation.WriteReport(report);
                return;
            }
            report.status = EditorApplication.isPlaying ? "starting-runtime" : "entering-play-mode";
            AIDemoRuntimeValidation.WriteReport(report);
            SessionState.SetString(AIDemoRuntimeValidation.RequestKey, JsonUtility.ToJson(request));
            SessionState.SetString(AIDemoRuntimeValidation.ReportKey, JsonUtility.ToJson(report));
            SessionState.SetBool(AIDemoRuntimeValidation.ActiveKey, true);
            SessionState.SetBool(AIDemoRuntimeValidation.PendingKey, true);
            if (EditorApplication.isPlaying) AIDemoRuntimeValidation.StartRequested();
            else EditorApplication.EnterPlaymode();
        }
        catch (Exception error)
        {
            report.failures.Add(error.ToString()); report.status = "failed";
            SessionState.SetBool(AIDemoRuntimeValidation.ActiveKey, false);
            SessionState.SetBool(AIDemoRuntimeValidation.PendingKey, false);
            AIDemoRuntimeValidation.WriteReport(report);
        }
    }

    static void PlayModeChanged(PlayModeStateChange state)
    {
        if (state == PlayModeStateChange.EnteredPlayMode && SessionState.GetBool(AIDemoRuntimeValidation.PendingKey, false))
            EditorApplication.delayCall += AIDemoRuntimeValidation.StartRequested;
        if (state == PlayModeStateChange.EnteredEditMode && SessionState.GetBool(AIDemoRuntimeValidation.ActiveKey, false))
        {
            SessionState.SetBool(AIDemoRuntimeValidation.ActiveKey, false);
            SessionState.SetBool(AIDemoRuntimeValidation.PendingKey, false);
            AIDemoRuntimeValidation.WriteEarlyFailure("Validation was interrupted by leaving Play Mode.");
        }
    }
}
#endif
