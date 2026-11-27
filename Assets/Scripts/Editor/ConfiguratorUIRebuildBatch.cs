using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Batch entry: rebuild the baked UI in ConfiguratorScene, run the wiring
/// check on the result in edit mode, save the scene and write
/// <c>Logs/ui-rebuild.txt</c>. Exits 1 when the rebuild fails or the check
/// finds anything.
///
///   Unity.exe -batchmode -projectPath . -executeMethod ConfiguratorUIRebuildBatch.Run -quit
///
/// Run WITHOUT -nographics: the rebuild renders part thumbnails.
///
/// This exists because the UI is baked into the scene by ConfiguratorUIBuilder
/// and the geometry it bakes comes from constants in UIChrome. When a constant
/// moves, the scene must be rebuilt or every runtime bootstrap positions itself
/// for a dock that is not there (UIWiringCheck now fails on that disagreement).
/// The editor with the scene open cannot be driven from outside, so the
/// isolated validation copy (README §14) is rebuilt here and the saved scene
/// carried back.
/// </summary>
public static class ConfiguratorUIRebuildBatch
{
    const string ScenePath = "Assets/Scenes/ConfiguratorScene.unity";
    const string ReportPath = "Logs/ui-rebuild.txt";

    public static void Run()
    {
        var scene = EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        bool rebuilt = ConfiguratorUIBuilder.RebuildNonInteractive();

        // Layout groups and text meshes settle on a canvas update; the check
        // measures rects, so give it settled ones.
        Canvas.ForceUpdateCanvases();
        int checks = UIWiringCheck.RunAll(out List<string> failures);

        bool saved = rebuilt && EditorSceneManager.SaveScene(scene);
        AssetDatabase.SaveAssets();

        Directory.CreateDirectory("Logs");
        var report = new StringBuilder();
        report.Append("rebuilt=").Append(rebuilt).Append(" saved=").Append(saved)
              .Append("; ").Append(checks).Append(" wiring checks; ")
              .Append(failures.Count).Append(" failures\n");
        foreach (string failure in failures)
            report.Append("FAIL ").Append(failure).Append('\n');
        File.WriteAllText(ReportPath, report.ToString());
        Debug.Log("[UI rebuild] " + report);

        if (!rebuilt || failures.Count > 0)
            EditorApplication.Exit(1);
    }
}
