#if UNITY_EDITOR
using System;
using System.IO;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>Explicit file-request bridge for the currently open editor. It waits
/// for edit mode and builds an on-disk scene copy; it never saves/replaces the
/// user's open scene and never starts itself merely because scripts reload.</summary>
[InitializeOnLoad]
public static class AIDemoBuildBridge
{
    public const string TriggerPath = "Temp/ai-demo-build.request";
    public const string ReportPath = "Logs/ai-demo/windows-build-report.json";
    const string EntryScene = "Assets/Scenes/ConfiguratorScene.unity";
    const string SnapshotFolder = "Assets/__AIDemoBuildSnapshot";
    static double _nextPoll;
    static bool _building;

    [Serializable] public sealed class Request
    {
        public string outputName;
        public bool development;
    }
    [Serializable] public sealed class Result
    {
        public string status, startedUtc, finishedUtc, outputDirectory, playerPath, error;
        public string sourceScene = EntryScene;
        public string scenePolicy = "Builds the saved scene asset; open unsaved scene edits remain untouched and are excluded.";
        public string[] unsavedScenes;
        public bool development;
    }
    static AIDemoBuildBridge() => EditorApplication.update += Poll;

    static void Poll()
    {
        if (_building || EditorApplication.timeSinceStartup < _nextPoll) return;
        _nextPoll = EditorApplication.timeSinceStartup + 1;
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling ||
            EditorApplication.isUpdating || !File.Exists(TriggerPath)) return;
        Request request;
        try
        {
            string json = File.ReadAllText(TriggerPath);
            request = string.IsNullOrWhiteSpace(json) ? new Request() : JsonUtility.FromJson<Request>(json);
            if (request == null) throw new InvalidOperationException("Invalid build request.");
            File.Delete(TriggerPath);
        }
        catch (IOException) { return; }
        catch (Exception e)
        {
            File.Delete(TriggerPath);
            Write(new Result { status = "failed", error = e.Message, finishedUtc = DateTime.UtcNow.ToString("O") });
            return;
        }
        Build(request);
    }

    static void Build(Request request)
    {
        _building = true;
        var dirty = new System.Collections.Generic.List<string>();
        for (int i = 0; i < SceneManager.sceneCount; i++)
        {
            Scene scene = SceneManager.GetSceneAt(i);
            if (scene.isDirty) dirty.Add(string.IsNullOrEmpty(scene.path) ? scene.name : scene.path);
        }
        var result = new Result { status = "building", startedUtc = DateTime.UtcNow.ToString("O"),
            unsavedScenes = dirty.ToArray(), development = request.development };
        string snapshotPath = null;
        bool createdFolder = false;
        try
        {
            string name = string.IsNullOrWhiteSpace(request.outputName)
                ? "AI-Demo-Windows-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff") : request.outputName;
            if (!Regex.IsMatch(name, "^[A-Za-z0-9][A-Za-z0-9_-]{0,95}$"))
                throw new BuildFailedException("outputName must be a simple directory name of letters, digits, hyphens or underscores.");
            string project = Directory.GetParent(Application.dataPath).FullName;
            result.outputDirectory = Path.GetFullPath(Path.Combine(project, "Builds", name));
            if (Directory.Exists(result.outputDirectory))
                throw new BuildFailedException("Choose a new outputName; this build never overwrites a previous package.");
            result.playerPath = Path.Combine(result.outputDirectory, "configurator.exe");
            if (!File.Exists(EntryScene)) throw new BuildFailedException("The saved ConfiguratorScene asset is unavailable.");
            Write(result);
            if (!AssetDatabase.IsValidFolder(SnapshotFolder))
            {
                AssetDatabase.CreateFolder("Assets", "__AIDemoBuildSnapshot");
                createdFolder = true;
            }
            snapshotPath = SnapshotFolder + "/ConfiguratorScene-" + Guid.NewGuid().ToString("N") + ".unity";
            // Copy from disk, not EditorSceneManager.SaveScene: no open dirty
            // scene is saved implicitly and the build cannot pick its live state.
            File.Copy(EntryScene, snapshotPath, false);
            AssetDatabase.ImportAsset(snapshotPath, ImportAssetOptions.ForceSynchronousImport);
            ConfiguratorBuild.BuildWindowsSnapshot(snapshotPath, result.outputDirectory, request.development);
            result.status = "succeeded";
        }
        catch (Exception e) { result.status = "failed"; result.error = e.Message; }
        finally
        {
            if (snapshotPath != null && File.Exists(snapshotPath)) AssetDatabase.DeleteAsset(snapshotPath);
            if (createdFolder && Directory.Exists(SnapshotFolder) && Directory.GetFileSystemEntries(SnapshotFolder).Length == 0)
                AssetDatabase.DeleteAsset(SnapshotFolder);
            result.finishedUtc = DateTime.UtcNow.ToString("O");
            Write(result);
            _building = false;
        }
        Debug.Log("[AI demo build] " + result.status + ": " + (result.error ?? result.playerPath));
    }
    static void Write(Result result)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(ReportPath));
        File.WriteAllText(ReportPath, JsonUtility.ToJson(result, true));
    }
}
#endif
