#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Importing a design code into the Blocks library on this device. The card
/// must get a photograph of THAT design — its structure and the decor its
/// code carries, on the catalogue lattice — never the live camera view; its
/// millimetre size comes from the staged structure; NSS1 codes stay refused
/// with the My Projects note; a code already in the collection is reported,
/// not filed twice; and staging a master while designing leaves the live
/// build where it is. Runs in the real scene after the Decor suites. Every
/// record it writes under Application.persistentDataPath/Pieces is deleted
/// again.
/// </summary>
public static class BlockImportRegression
{
    public static IEnumerator RunAll(Action<string> failure)
    {
        int checks = 0;
        void Check(bool pass, string message)
        {
            checks++;
            if (!pass) failure("Block import: " + message);
        }

        BlocksPanelUI panel = Object.FindFirstObjectByType<BlocksPanelUI>(FindObjectsInactive.Include);
        UIAddBlockDialog dialog = Object.FindFirstObjectByType<UIAddBlockDialog>(FindObjectsInactive.Include);
        PieceInstanceFactory factory = Object.FindFirstObjectByType<PieceInstanceFactory>();
        BuildController build = Object.FindFirstObjectByType<BuildController>();
        DockTabs dock = Object.FindFirstObjectByType<DockTabs>();
        SpaceModeController mode = Object.FindFirstObjectByType<SpaceModeController>();
        Check(panel != null && dialog != null && factory != null && build != null && dock != null,
            "The real scene must hold the Blocks page, the Add dialog, the piece factory and the build controller.");
        if (panel == null || dialog == null || factory == null || build == null || dock == null) yield break;

        MethodInfo import = typeof(BlocksPanelUI).GetMethod("ImportCode", BindingFlags.Instance | BindingFlags.NonPublic);
        Check(import != null, "BlocksPanelUI.ImportCode is the import entry point.");
        if (import == null) yield break;

        if (mode != null && SpaceModeController.Active)
        {
            mode.ExitSpaceMode();
            yield return null;
        }

        // A one-post design carrying a mattress (or the first available prop) above the post.
        PartRegistry.TryGetCode("V9", out int partCode);
        var model = new ConfigurationModel();
        model.Beams.Add(new BeamRecord { PartCode = partCode, OrientIndex = 0 });
        string assetId = AvailableAsset("neospace.decor.mattress");
        if (assetId != null)
            model.Decor.Add(new DecorRecord { InstanceId = "import-decor", AssetId = assetId, X = .3f, Y = .8f, Z = 0f });
        string code = ConfigurationCodec.Encode(model);

        DockTabs.Mode oldMode = dock.CurrentMode;
        DockTabs.Page oldPage = dock.CurrentPage;
        var before = new HashSet<string>(StringComparer.Ordinal);
        foreach (PieceLibrary.PieceRecord existing in PieceLibrary.LoadAll()) before.Add(existing.id);
        int liveBeams = LiveBeamCount(build);
        bool suspendedBefore = BuildHistory.Suspended;
        Camera cam = build.cam != null ? build.cam : Camera.main;
        string newId = null;
        GameObject stage = null;
        var stageDecor = new List<DecorInstance>();

        try
        {
            dock.SetMode(DockTabs.Mode.Design);
            dock.Show(DockTabs.Page.Designs);
            yield return null;
            Check(panel.isActiveAndEnabled, "The Blocks page is open for the import.");

            // NSS1 codes hold a whole scene: refused, with the note that says so.
            import.Invoke(panel, new object[] { dialog, "NSS1-not-a-design" });
            Check(dialog.noteText != null && dialog.noteText.text.Contains("space code"),
                "An NSS1 code is refused with the My Projects note.");
            Check(PieceLibrary.LoadAll().Count == before.Count, "An NSS1 code files no card.");

            import.Invoke(panel, new object[] { dialog, code });
            PieceLibrary.PieceRecord record = null;
            for (int frame = 0; frame < 600 && record == null; frame++)
            {
                yield return null;
                foreach (PieceLibrary.PieceRecord candidate in PieceLibrary.LoadAll())
                    if (!before.Contains(candidate.id)) { record = candidate; break; }
            }
            Check(record != null, "Importing a valid design code files a card.");
            if (record == null) yield break;
            newId = record.id;

            Check(record.code == code && record.beamCount == 1, "The card keeps the imported code and its part count.");
            Check(record.hasThumbnail, "The imported card has a thumbnail.");
            Check(BuildHistory.Suspended == suspendedBefore, "Import staging gives build history back.");
            Check(LiveBeamCount(build) == liveBeams, "Import staging leaves the live build in place.");

            // The same staging pass the import photographed: structure plus preview decor.
            GameObject master = null;
            factory.GetMaster(record.id, code, m => master = m);
            for (int frame = 0; frame < 300 && master == null; frame++) yield return null;
            Check(master != null, "The imported design's master is available for the photo stage.");
            if (master != null)
            {
                // Size fields are the staged structure's footprint (the master's
                // box), whichever way the code lays the post; the post's 745 mm
                // is its longest side.
                var masterBox = master.GetComponent<BoxCollider>();
                float toMm = NeospaceUnits.MetersToMm;
                int longest = Mathf.Max(record.widthMm, record.depthMm, record.heightMm);
                Check(masterBox != null &&
                      Mathf.Abs(record.widthMm - Mathf.RoundToInt(masterBox.size.x * toMm)) <= 1 &&
                      Mathf.Abs(record.depthMm - Mathf.RoundToInt(masterBox.size.z * toMm)) <= 1 &&
                      Mathf.Abs(record.heightMm - Mathf.RoundToInt(masterBox.size.y * toMm)) <= 1 &&
                      longest >= 600 && longest <= 900,
                    $"The card's size comes from the staged structure ({record.widthMm} × {record.depthMm} × {record.heightMm} mm).");

                stage = factory.CreatePhotoStage(master, code, stageDecor);
                for (int frame = 0; frame < 120 && AnyLoading(stageDecor); frame++) yield return null;
                Check(stage != null && stage.activeInHierarchy, "The photo stage is an active clone of the master.");
                Check(stageDecor.Count == model.Decor.Count, "The photo stage spawns the code's decor.");
                bool previews = true;
                foreach (DecorInstance decor in stageDecor) previews &= decor != null && decor.IsPreview;
                Check(previews, "Photo-stage decor are previews (outside captures, history and picking).");
                Check(PieceInstanceFactory.TryStageBounds(stage, stageDecor, out Bounds bounds), "The photo stage has renderer bounds.");
                var box = master.GetComponent<BoxCollider>();
                if (assetId != null && box != null)
                    Check(bounds.size.y > box.size.y + NeospaceUnits.Mm(100f), "The photo frames the decor above the structure, not just the structure.");

                var keep = new List<Transform> { stage.transform };
                foreach (DecorInstance decor in stageDecor) if (decor != null) keep.Add(decor.transform);
                Texture2D staged = ThumbnailCapture.FramedIsolated(cam, bounds, keep);
                Texture2D emptyStage = ThumbnailCapture.FramedIsolated(cam, bounds, new List<Transform>());
                Texture2D card = PieceLibrary.LoadThumbnail(record.id);
                Texture2D live = ThumbnailCapture.Plain(cam);
                Check(card != null, "The thumbnail PNG exists in the library folder.");
                if (card != null && staged != null && emptyStage != null)
                {
                    Check(MeanDifference(staged, emptyStage) > .01f, "The photograph draws the design (it differs from the empty lattice).");
                    Check(MeanDifference(card, staged) < .02f, "The card's picture is the isolated staging photograph.");
                    if (live != null)
                        Check(MeanDifference(card, live) > .01f, "The card's picture is not the live camera view.");
                    string evidence = Path.Combine("Logs", "import-thumbnail.png");
                    File.WriteAllBytes(evidence, card.EncodeToPNG());
                    Debug.Log($"Block import evidence: the imported card's thumbnail is at {evidence} ({card.width} × {card.height}).");
                }
                foreach (Texture2D texture in new[] { staged, emptyStage, card, live })
                    if (texture != null) Object.Destroy(texture);

                factory.DestroyPhotoStage(stage, stageDecor);
                stage = null;
                stageDecor.Clear();
            }

            // A code already in the collection reports its card and files nothing new.
            int count = PieceLibrary.LoadAll().Count;
            import.Invoke(panel, new object[] { dialog, code });
            yield return null;
            yield return null;
            Check(PieceLibrary.LoadAll().Count == count, "Re-importing a code already in the collection adds no second card.");
            Check(dialog.noteText != null && dialog.noteText.text.Contains("Already in this collection"),
                "Re-importing a code reports the existing card.");
        }
        finally
        {
            if (stage != null && factory != null) factory.DestroyPhotoStage(stage, stageDecor);
            if (newId != null) PieceLibrary.Delete(newId);
            dialog.Close();
            dock.SetMode(oldMode);
            dock.Show(oldPage);
            panel.Refresh();
        }
        Debug.Log($"[Block import] {checks} checks.");
    }

    static string AvailableAsset(string preferred)
    {
        DecorAssetDefinition asset = DecorLibrary.Find(preferred);
        if (asset != null && asset.IsAvailable) return asset.Id;
        foreach (DecorAssetDefinition entry in DecorLibrary.Entries)
            if (entry != null && entry.IsAvailable) return entry.Id;
        return null;
    }

    static bool AnyLoading(List<DecorInstance> decor)
    {
        foreach (DecorInstance instance in decor)
            if (instance != null && instance.IsLoading) return true;
        return false;
    }

    static int LiveBeamCount(BuildController build)
    {
        int ghostMask = build != null ? build.ghostLayerMask.value : 0;
        var roots = new HashSet<Transform>();
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
        {
            Transform root = conn.transform.root;
            if ((ghostMask & (1 << root.gameObject.layer)) == 0 && StructureClipboard.CleanPartId(root.name) != null)
                roots.Add(root);
        }
        return roots.Count;
    }

    /// <summary>Mean per-pixel colour difference (largest channel), 0 = identical.</summary>
    static float MeanDifference(Texture2D a, Texture2D b)
    {
        if (a == null || b == null || a.width != b.width || a.height != b.height) return 1f;
        Color32[] pa = a.GetPixels32();
        Color32[] pb = b.GetPixels32();
        float total = 0f;
        for (int i = 0; i < pa.Length; i++)
        {
            int d = Mathf.Max(Mathf.Abs(pa[i].r - pb[i].r), Mathf.Abs(pa[i].g - pb[i].g), Mathf.Abs(pa[i].b - pb[i].b));
            total += d / 255f;
        }
        return pa.Length > 0 ? total / pa.Length : 0f;
    }
}
#endif
