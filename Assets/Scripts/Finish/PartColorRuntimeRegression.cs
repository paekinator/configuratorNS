#if UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>
/// Real-scene checks for individual part colours and colour groups, run in
/// the configurator scene after the finish regressions. One wall bay is
/// built through the real placement code; then: a ray onto a veneer picks
/// that veneer, one veneer takes its own colour, a whole frame takes one,
/// a panel and a veneer join a group and recolour together, regeneration
/// keeps the colours, the design code carries them, undo reverts a group
/// recolour, a palette pick is its own undo step, a cleared build restores
/// from the code with its palette and groups (the design's palette, not the
/// user's preferred one, which PlayerPrefs keep and a load never touches),
/// Clear all returns to the preferred pair and undo brings the design's
/// back, and a Space master bakes group colours into its frozen parts.
///
/// PlayerPrefs are left exactly as found: both palette keys are snapshotted
/// at the start and written back (or deleted) in the end.
/// </summary>
public static class PartColorRuntimeRegression
{
    const float PollWaitSeconds = 0.45f;

    // FinishStyle's preferred-palette keys (the constants there are private).
    const string PanelPrefKey = "Finish.PanelSwatch";
    const string DressingPrefKey = "Finish.DressingSwatch";

    public static IEnumerator RunAll(Action<string> failure)
    {
        int checks = 0, failed = 0;
        void Check(bool passed, string label)
        {
            checks++;
            if (passed) return;
            failed++;
            failure("Part colours: " + label);
        }

        var build = Object.FindFirstObjectByType<BuildController>();
        var history = Object.FindFirstObjectByType<BuildHistory>();
        var spawner = Object.FindFirstObjectByType<TemplateSpawner>();
        PanelSlotManager slots = build != null ? build.panelSlotManager : null;
        FinishController finish = FinishController.Ensure();
        Check(build != null && history != null && spawner != null && slots != null,
            "The real scene with build, history, spawner and slot manager must be available.");
        if (build == null || history == null || spawner == null || slots == null)
            yield break;

        bool previousSuspended = BuildHistory.Suspended;
        BuildHistory.Suspended = false;
        List<ColorGroupRecord> groupsBefore = PartColorGroups.Snapshot();
        string panelBefore = FinishStyle.PanelSwatchId;
        string dressingBefore = FinishStyle.DressingSwatchId;
        bool hadPanelPref = PlayerPrefs.HasKey(PanelPrefKey);
        bool hadDressingPref = PlayerPrefs.HasKey(DressingPrefKey);
        string panelPrefBefore = PlayerPrefs.GetString(PanelPrefKey);
        string dressingPrefBefore = PlayerPrefs.GetString(DressingPrefKey);
        var hidden = new List<GameObject>();
        try
        {
            SpacePlanningUI.Hide();
            if (SpaceModeController.Active)
                Object.FindFirstObjectByType<SpaceModeController>()?.ExitSpaceMode();
            Object.FindFirstObjectByType<TemplateSession>()?.SetTool(GuidedTemplateTool.None);
            build.SetCurrentPart(null);
            finish.SetOn(false, announce: false);
            history.ClearAll();
            yield return Wait();
            PartColorGroups.Clear();

            // ---- Adopting a design's palette never touches the preferred palette ----
            string panelPref = PlayerPrefs.GetString(PanelPrefKey);
            string dressingPref = PlayerPrefs.GetString(DressingPrefKey);
            FinishStyle.ApplyDesignPalette(FinishStyle.CodeOf("sky"), FinishStyle.CodeOf("silver"));
            Check(FinishStyle.PanelSwatchId == "sky" && FinishStyle.DressingSwatchId == "silver",
                "Adopting a design's palette pair sets the open design's palette.");
            Check(PlayerPrefs.GetString(PanelPrefKey) == panelPref && PlayerPrefs.GetString(DressingPrefKey) == dressingPref,
                "Adopting a design's palette pair leaves the preferred palette in PlayerPrefs unchanged.");
            FinishStyle.ApplyDesignPalette(FinishStyle.CodeOf("ivory"), FinishStyle.CodeOf("cognac"));

            // ---- Fixture: one wall bay — V9 posts 704 mm apart, H7 beams at rows 0 and 8, boards on both sides ----
            Quaternion upright = Quaternion.Euler(build.v3RotationEuler);
            if (build.partDatabase.TryGet("V9", out var entry) && entry.overrideVPlacement)
                upright = Quaternion.Euler(entry.vRotationEuler);
            var posts = build.PlacePartsBatch(new List<TemplatePartPose>
            {
                new TemplatePartPose("V9", Vector3.zero, upright, "colour-regression"),
                new TemplatePartPose("V9", new Vector3(NeospaceUnits.Mm(704f), 0f, 0f), upright, "colour-regression")
            }, seatVerticalsOnFloor: true, validateOverlap: false);
            Check(posts.Placed == 2 && posts.Instances != null && posts.Instances.Count == 2, "Two V9 posts must place.");
            if (posts.Placed != 2 || posts.Instances == null || posts.Instances.Count != 2)
                yield break;
            Transform postA = posts.Instances[0].transform;
            Transform postB = posts.Instances[1].transform;
            Vector3 postAPos = postA.position;
            Quaternion postARot = postA.rotation;
            yield return null;

            FrameOverlapResolver.TryBuildRecord(postA, out var recA);
            FrameOverlapResolver.TryBuildRecord(postB, out var recB);
            var a = new Vector3(recA.Center.x, 0f, recA.Center.z);
            var b = new Vector3(recB.Center.x, 0f, recB.Center.z);
            float y0 = recA.EndA.y;
            float y8 = recA.EndA.y + 8 * NeospaceUnits.ModuleMeters;
            Check(spawner.TryPlaceConnectorAtHeight(a, b, y0, 7, out string low), "The lower H7 must place: " + low);
            Check(spawner.TryPlaceConnectorAtHeight(a, b, y8, 7, out string high), "The upper H7 must place: " + high);
            yield return null;
            Vector3 bay = (a + b) * 0.5f;
            bay.y = (y0 + y8) * 0.5f;
            int boards = spawner.PlacePanelsNear(bay, Vector3.forward, bothSides: true);
            Check(boards == 2, $"Two boards must seat in the bay (got {boards}).");
            BuildHistory.NotifyChanged();
            yield return Wait();

            finish.SetOn(true, announce: false);
            yield return Wait();
            var partsA = new List<FinishPartRef>();
            finish.CollectPartsOn(postA, partsA);
            FinishPartRef veneer = partsA.Find(p => p.Model.StartsWith("Veneer", StringComparison.Ordinal));
            FinishPartRef other = partsA.Find(p => p != veneer && p.Model.StartsWith("Veneer", StringComparison.Ordinal));
            Check(veneer != null && other != null, $"Post A must carry at least two veneers (got {partsA.Count} dressing parts).");
            if (veneer == null || other == null)
                yield break;
            DressingKey veneerKey = veneer.Key;
            DressingKey otherKey = other.Key;

            // ---- Picking: a ray onto a veneer finds that veneer ----
            Renderer veneerRenderer = veneer.GetComponentInChildren<Renderer>();
            Vector3 centre = veneerRenderer.bounds.center;
            Vector3 outward = centre - recA.Center;
            outward.y = 0f;
            outward.Normalize();
            var ray = new Ray(centre + outward * 0.3f, -outward);
            Check(finish.TryPickPart(ray, out FinishPartRef picked, out float distance) && picked == veneer && distance < 0.31f,
                "A ray onto a veneer picks that veneer.");
            var away = new Ray(centre + outward * 0.3f + Vector3.up * 5f, -outward);
            Check(!finish.TryPickPart(away, out _, out _), "A ray past the dressing picks nothing.");

            // ---- One veneer ----
            int sage = FinishStyle.CodeOf("sage");
            int charcoal = FinishStyle.CodeOf("charcoal");
            int sky = FinishStyle.CodeOf("sky");
            int blush = FinishStyle.CodeOf("blush");
            PartColorTag.SetDressingColor(postA, veneerKey, PartColor.Of(sage));
            BuildHistory.NotifyChanged();
            yield return null;
            Check(MaterialName(veneer) == "FinishDressing_sage", $"The coloured veneer wears sage (wears {MaterialName(veneer)}).");
            Check(MaterialName(other) == "FinishDressing_cognac", $"The other veneer stays on the palette (wears {MaterialName(other)}).");

            // ---- Whole frame ----
            PartColorTag.SetWholeFrameColor(postB, PartColor.Of(charcoal));
            BuildHistory.NotifyChanged();
            yield return null;
            var partsB = new List<FinishPartRef>();
            finish.CollectPartsOn(postB, partsB);
            Check(partsB.Count > 0 && partsB.TrueForAll(p => MaterialName(p) == "FinishDressing_charcoal"),
                "Every veneer and cap on post B wears the frame colour.");
            Check(FeetStayBlack(), "Feet stay black whatever the colours.");

            // ---- Panels and a colour group ----
            var panels = new List<PanelInstance>(Object.FindObjectsByType<PanelInstance>(FindObjectsSortMode.None));
            panels.RemoveAll(p => p == null || !p.gameObject.activeInHierarchy);
            Check(panels.Count == 2, $"Two live panels expected (got {panels.Count}).");
            if (panels.Count < 2)
                yield break;
            int group = PartColorGroups.Create(sky);
            PartColorTag.SetPanelColor(panels[0].gameObject, PartColor.InGroup(group), notify: false);
            PartColorTag.SetDressingColor(postA, otherKey, PartColor.InGroup(group), notify: false);
            PartColorTag.NotifyChanged();
            BuildHistory.NotifyChanged();
            yield return Wait();
            Check(MaterialName(panels[0].gameObject) == "FinishPanel_sky" && MaterialName(other) == "FinishDressing_sky",
                $"A grouped panel and a grouped veneer wear the group swatch ({MaterialName(panels[0].gameObject)}, {MaterialName(other)}).");
            Check(MaterialName(panels[1].gameObject) == "FinishPanel_ivory",
                $"The ungrouped panel stays on the palette ({MaterialName(panels[1].gameObject)}).");

            PartColorGroups.Set(group, blush);
            BuildHistory.NotifyChanged();
            yield return Wait();
            Check(MaterialName(panels[0].gameObject) == "FinishPanel_blush" && MaterialName(other) == "FinishDressing_blush",
                "Recolouring the group recolours every member uniformly.");
            Check(MaterialName(veneer) == "FinishDressing_sage", "A part outside the group keeps its own colour.");

            // ---- Multi-selection of finishes: the rectangle sync and selecting a group itself ----
            PartColorSelection selection = PartColorSelection.Instance;
            MarqueeSelectionController marquee = MarqueeSelectionController.Instance;
            Check(selection != null && marquee != null, "The veneer selection and the marquee must exist in the real scene.");
            if (selection != null && marquee != null)
            {
                selection.SyncRect(new HashSet<FinishPartRef> { veneer, other });
                Check(selection.Count == 2 && selection.Contains(veneer) && selection.Contains(other),
                    "A rectangle over two veneers selects both.");
                selection.SyncRect(new HashSet<FinishPartRef> { other });
                Check(selection.Count == 1 && !selection.Contains(veneer), "A veneer that leaves the rectangle drops out.");
                selection.SyncRect(new HashSet<FinishPartRef>());
                Check(selection.Count == 0, "An empty rectangle clears the veneer selection.");

                int members = PartColorSelection.SelectGroup(group);
                Check(members == 2 && marquee.Selected.Count == 1 && selection.Count == 1 && selection.Contains(other),
                    $"Selecting the group itself picks its panel and its veneer ({members} members, {marquee.Selected.Count} parts, {selection.Count} veneers).");
                Check(PartColorTag.CountGroupMembers(group) == 2, "The group reports two members.");
                marquee.ClearSelection();
                marquee.HideActionCard();
                PartColorSelection.ClearAll();
                yield return Wait();
                Check(MaterialName(panels[0].gameObject) == "FinishPanel_blush",
                    "A panel deselected after a group selection wears its group colour again.");
            }

            // ---- A palette pick is one undo step of the open design ----
            FinishStyle.SetPanelSwatch("blush");
            BuildHistory.NotifyChanged();
            yield return Frames(2);
            Check(FinishStyle.PanelSwatchId == "blush" && PlayerPrefs.GetString(PanelPrefKey) == "blush",
                "Picking a palette swatch sets the open design's palette and the preferred one.");
            Check(history.CanUndo, "A palette pick can be undone.");
            history.Undo();
            yield return Wait();
            yield return Wait();
            Check(FinishStyle.PanelSwatchId == "ivory", $"Undo returns the palette to the previous pair (panels are {FinishStyle.PanelSwatchId}).");
            Check(history.CanRedo && PartColorGroups.SwatchOf(group) == blush &&
                  PlacedPartLookup.FindInScene("V9", postAPos, postARot, build.ghostLayerMask.value) != null,
                "Undo of a palette pick is its own step: the group recolour and the parts stay.");
            Check(PlayerPrefs.GetString(PanelPrefKey) == "blush",
                "Undo restores the design's palette without rewriting the preferred one.");

            // ---- Undo / redo of the group recolour (the latest history step) ----
            string beforeUndo = ConfigurationCode.Encode(build);
            history.Undo();
            yield return Wait();
            yield return Wait();
            Check(PartColorGroups.SwatchOf(group) == sky,
                $"Undo reverts the group recolour (group is {FinishStyle.LabelOf(PartColorGroups.SwatchOf(group))}).");
            Transform undoneA = PlacedPartLookup.FindInScene("V9", postAPos, postARot, build.ghostLayerMask.value);
            FinishPartRef undoneVeneer = undoneA != null ? finish.FindPart(undoneA, veneerKey) : null;
            Check(undoneVeneer != null && MaterialName(undoneVeneer) == "FinishDressing_sage",
                "Undo rebuilds the frames with their own colours.");
            history.Redo();
            yield return Wait();
            yield return Wait();
            Check(PartColorGroups.SwatchOf(group) == blush, "Redo re-applies the group recolour.");
            Check(ConfigurationCode.Encode(build) == beforeUndo, "Undo and redo restore the exact coloured design.");

            // History rebuilt every part: pick post A up again by pose.
            postA = PlacedPartLookup.FindInScene("V9", postAPos, postARot, build.ghostLayerMask.value);
            Check(postA != null, "Post A is found again after redo.");
            if (postA == null)
                yield break;

            // ---- Regeneration keeps the colours (the dressing is rebuilt from scratch) ----
            finish.SetOn(false, announce: false);
            yield return Wait();
            finish.SetOn(true, announce: false);
            yield return Wait();
            FinishPartRef veneerAgain = finish.FindPart(postA, veneerKey);
            FinishPartRef otherAgain = finish.FindPart(postA, otherKey);
            Check(veneerAgain != null && MaterialName(veneerAgain) == "FinishDressing_sage",
                "A regenerated veneer finds its own colour again at the same address.");
            Check(otherAgain != null && MaterialName(otherAgain) == "FinishDressing_blush",
                "A regenerated grouped veneer finds its group colour again.");

            // ---- The design code carries it all ----
            string code = ConfigurationCode.Encode(build);
            ConfigurationModel model = ConfigurationCode.Decode(code);
            Check(model.HasColorData && model.ColorGroups.Count == 1 && model.ColorGroups[0].Swatch == blush,
                "The design code carries the colour group.");
            int colouredPanels = model.Panels.FindAll(p => !p.Color.IsDefault).Count;
            int colouredBeams = model.Beams.FindAll(bm => bm.Dressing != null && bm.Dressing.Count > 0).Count;
            Check(colouredPanels == 1 && colouredBeams == 2,
                $"The design code carries 1 coloured panel and 2 coloured frames (got {colouredPanels}, {colouredBeams}).");
            Check(model.BasePanelSwatch == FinishStyle.CodeOf("ivory") && model.BaseDressingSwatch == FinishStyle.CodeOf("cognac"),
                "The design code carries the palette pair.");
            string quote = PartColorTag.DescribeScene(build.ghostLayerMask.value);
            Check(quote.Contains("Colour group " + group) && quote.Contains("Blush"), "The quote breakdown lists the group and its colour.");

            // ---- Clear, then load the code back: palette, groups, colours ----
            history.ClearAll();
            yield return Wait();
            Check(PartColorGroups.Count == 0, "Clearing the build clears its colour groups.");
            // The user's preferred palette is sky + silver from here on: the
            // pickers write it, so the design's ivory + cognac stands apart.
            FinishStyle.SetPanelSwatch("sky");
            FinishStyle.SetDressingSwatch("silver");
            Check(PlayerPrefs.GetString(PanelPrefKey) == "sky" && PlayerPrefs.GetString(DressingPrefKey) == "silver",
                "Picking both swatches writes the preferred palette.");
            ConfigurationRestorer restorer = ConfigurationCode.GetOrCreateRestorer(build);
            ConfigurationRestorer.Report report = default;
            bool done = false;
            restorer.Restore(model, r => { report = r; done = true; });
            yield return Frames(10);
            yield return Wait();
            Check(done && report.Succeeded, "The coloured design restores: " + report.Error);
            Check(FinishStyle.PanelSwatchId == "ivory" && FinishStyle.DressingSwatchId == "cognac",
                "Loading a design adopts its palette pair.");
            Check(PlayerPrefs.GetString(PanelPrefKey) == "sky" && PlayerPrefs.GetString(DressingPrefKey) == "silver",
                "Loading a design leaves the preferred palette alone.");
            Check(PartColorGroups.Count == 1 && PartColorGroups.SwatchOf(group) == blush,
                "Loading a design restores its colour groups.");
            // Whole-millimetre codes may move a derived panel centre across a
            // rounding boundary, so the bytes are not compared; the colour
            // content is (flag, palette, groups, every coloured part).
            string reloadedCode = ConfigurationCode.Encode(build);
            ConfigurationModel reloaded = ConfigurationCode.Decode(reloadedCode);
            string expectedColors = ColorSignature(model);
            string actualColors = ColorSignature(reloaded);
            Check(expectedColors == actualColors,
                "A restored coloured design carries the same colours, groups and palette as its code.\n--- expected ---\n" +
                expectedColors + "\n--- actual ---\n" + actualColors);
            if (reloadedCode != code)
                Debug.Log("[PartColorRegression] Restored code differs from its source in geometry only (whole-millimetre quantisation):\n" +
                          GeometryDiff(model, reloaded));
            Transform restoredA = PlacedPartLookup.FindInScene("V9", postAPos, postARot, build.ghostLayerMask.value);
            FinishPartRef restoredVeneer = restoredA != null ? finish.FindPart(restoredA, veneerKey) : null;
            Check(restoredVeneer != null && MaterialName(restoredVeneer) == "FinishDressing_sage",
                "The restored veneer wears its own colour.");
            FinishPartRef restoredOther = restoredA != null ? finish.FindPart(restoredA, otherKey) : null;
            Check(restoredOther != null && MaterialName(restoredOther) == "FinishDressing_blush",
                "The restored grouped veneer wears its group colour.");

            // ---- Clear all starts the empty design from the preferred palette; undo brings the design's back ----
            history.ClearAll();
            yield return Wait();
            Check(FinishStyle.PanelSwatchId == "sky" && FinishStyle.DressingSwatchId == "silver",
                $"Clearing the build returns the palette to the preferred pair (got {FinishStyle.PanelSwatchId} + {FinishStyle.DressingSwatchId}).");
            history.Undo();
            yield return Wait();
            yield return Wait();
            Check(FinishStyle.PanelSwatchId == "ivory" && FinishStyle.DressingSwatchId == "cognac",
                $"Undo of the clear brings the design's palette back (got {FinishStyle.PanelSwatchId} + {FinishStyle.DressingSwatchId}).");
            Check(PartColorGroups.Count == 1 && PartColorGroups.SwatchOf(group) == blush &&
                  PlacedPartLookup.FindInScene("V9", postAPos, postARot, build.ghostLayerMask.value) != null,
                "Undo of the clear brings the design's groups and parts back with its palette.");
            Check(PlayerPrefs.GetString(PanelPrefKey) == "sky" && PlayerPrefs.GetString(DressingPrefKey) == "silver",
                "Clear all and its undo leave the preferred palette alone.");

            // ---- A Space master keeps the colours with group colours baked in ----
            var factory = Object.FindFirstObjectByType<PieceInstanceFactory>();
            Check(factory != null, "The piece factory must exist in the real scene.");
            if (factory != null)
            {
                // Space Mode hides the live build before it stages a master;
                // do the same so the restorer parks nothing of ours.
                foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
                {
                    GameObject root = conn.transform.root.gameObject;
                    if (root.activeSelf && !hidden.Contains(root))
                    {
                        root.SetActive(false);
                        hidden.Add(root);
                    }
                }
                foreach (PanelInstance pi in Object.FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
                {
                    if (pi.gameObject.activeSelf)
                    {
                        pi.gameObject.SetActive(false);
                        hidden.Add(pi.gameObject);
                    }
                }
                BuildHistory.Suspended = true;
                GameObject master = null;
                done = false;
                factory.GetMaster("colour-regression", code, m => { master = m; done = true; });
                yield return Frames(12);
                Check(done && master != null, "A Space master builds from the coloured code.");
                if (master != null)
                {
                    PartColorTag[] tags = master.GetComponentsInChildren<PartColorTag>(true);
                    bool baked = true;
                    int colouredPanelTags = 0, colouredFrameTags = 0;
                    bool blushPanel = false;
                    foreach (PartColorTag t in tags)
                    {
                        if (t.panel.Group != 0) baked = false;
                        if (!t.panel.IsDefault) colouredPanelTags++;
                        if (t.panel.Swatch == blush) blushPanel = true;
                        if (t.dressing.Count > 0) colouredFrameTags++;
                        foreach (DressingColorEntry e in t.dressing)
                            if (e.Color.Group != 0) baked = false;
                    }
                    Check(colouredPanelTags == 1 && colouredFrameTags == 2 && baked,
                        $"The frozen master keeps part colours with group colours baked in ({colouredPanelTags} panels, {colouredFrameTags} frames, baked {baked}).");
                    Check(blushPanel, "The frozen grouped panel carries the group's swatch itself.");
                }
                Check(PartColorGroups.Count == 1 && PartColorGroups.SwatchOf(group) == blush,
                    "Preparing a piece leaves the design's colour groups untouched.");
                Check(FinishStyle.PanelSwatchId == "ivory", "Preparing a piece leaves the palette untouched.");
                BuildHistory.Suspended = false;
                foreach (GameObject go in hidden)
                    if (go != null) go.SetActive(true);
                hidden.Clear();
                slots.RebuildConnectionsAndRescanSlots();
            }

            // ---- Lite mode: recolour a group on a placed piece ----
            var mode = Object.FindFirstObjectByType<SpaceModeController>();
            Check(mode != null && mode.interaction != null && mode.history != null,
                "Space Mode must be configured in the real scene.");
            if (mode != null && mode.interaction != null && mode.history != null && !SpaceModeController.Active)
            {
                SpaceInteractionController interaction = mode.interaction;
                mode.EnterSpaceMode();
                yield return Frames(6);
                Check(SpaceModeController.Active, "Space Mode enters for the recolour check.");
                bool built = false;
                interaction.RebuildFromStates(new List<SpaceHistory.InstanceState>
                {
                    new SpaceHistory.InstanceState
                    {
                        PieceId = "colour-regression", PieceName = "Colour piece", Code = code,
                        Price = 0f, Position = Vector3.zero, YawDegrees = 0f
                    }
                }, () => built = true);
                yield return Frames(12);
                Check(built && interaction.InstanceCount == 1, "The coloured piece is placed in the space.");
                if (interaction.InstanceCount == 1)
                {
                    mode.history.ResetBaseline(interaction.CurrentStates());
                    SpaceInstance placed = interaction.Instances[0];
                    ((List<SpaceInstance>)interaction.Selected).Add(placed);
                    placed.SetSelected(true);

                    int pieces = interaction.RecolourGroup(code, group, sky, out string recolouredCode);
                    Check(pieces == 1 && !string.IsNullOrEmpty(recolouredCode) && recolouredCode != code,
                        "Recolouring a group in Lite re-issues the piece code.");
                    yield return Frames(15);
                    yield return Wait();

                    SpaceInstance fresh = interaction.InstanceCount == 1 ? interaction.Instances[0] : null;
                    Check(fresh != null && fresh != placed && fresh.code == recolouredCode &&
                          fresh.transform.position == Vector3.zero,
                        "The selected copy is rebuilt from the recoloured code at its own pose.");
                    bool panelSky = false, dressingSky = false;
                    if (fresh != null)
                    {
                        foreach (PartColorTag t in fresh.GetComponentsInChildren<PartColorTag>(true))
                        {
                            if (t.panel.Swatch == sky) panelSky = true;
                            foreach (DressingColorEntry e in t.dressing)
                                if (e.Color.Swatch == sky) dressingSky = true;
                        }
                    }
                    Check(panelSky && dressingSky, "The rebuilt copy's grouped panel and veneer wear the group's new colour.");
                    Check(fresh != null && fresh.IsSelected && interaction.Selected.Count == 1,
                        "The recoloured copy stays selected.");

                    ConfigurationModel reissued = ConfigurationCode.Decode(recolouredCode);
                    Check(reissued.ColorGroups.Count == 1 && reissued.ColorGroups[0].Swatch == sky &&
                          reissued.Beams.Count == model.Beams.Count && reissued.Panels.Count == model.Panels.Count,
                        "The re-issued code changes only the group's swatch.");
                    Check(mode.history.CanUndo, "A Lite recolour is one undo step.");
                    List<SpaceHistory.InstanceState> undone = mode.history.CanUndo ? mode.history.Undo() : null;
                    Check(undone != null && undone.Count == 1 && undone[0].Code == code,
                        "Undo returns to the original piece code.");
                }
                interaction.DeselectAll();
                interaction.RebuildFromStates(new List<SpaceHistory.InstanceState>());
                yield return Frames(3);
                mode.ExitSpaceMode();
                yield return Frames(3);
            }
        }
        finally
        {
            finish.SetOn(false, announce: false);
            BuildHistory.Suspended = false;
            foreach (GameObject go in hidden)
                if (go != null) go.SetActive(true);
            foreach (BeamConnections beam in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
                if (beam != null) Object.Destroy(beam.transform.root.gameObject);
            foreach (PanelInstance panel in Object.FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
                if (panel != null) Object.Destroy(panel.gameObject);
            PartColorGroups.Restore(groupsBefore);
            // PlayerPrefs exactly as found (a missing key stays missing), then
            // the open design's pair as it was.
            RestorePref(PanelPrefKey, hadPanelPref, panelPrefBefore);
            RestorePref(DressingPrefKey, hadDressingPref, dressingPrefBefore);
            PlayerPrefs.Save();
            FinishStyle.ApplyDesignPalette(FinishStyle.CodeOf(panelBefore), FinishStyle.CodeOf(dressingBefore));
            BuildHistory.Suspended = previousSuspended;
        }
        yield return null;
        slots.RebuildConnectionsAndRescanSlots();
        BuildHistory.NotifyChanged();
        yield return null;
        Debug.Log($"Part colour regression: {checks} checks, {failed} failures.");
    }

    /// <summary>Everything colour-related in a model, order-independent and free of millimetres.</summary>
    static string ColorSignature(ConfigurationModel m)
    {
        var lines = new List<string> { $"finish={m.FinishApplied} panel={m.BasePanelSwatch} dressing={m.BaseDressingSwatch}" };
        foreach (ColorGroupRecord g in m.ColorGroups)
            lines.Add($"group {g.Group}={g.Swatch}");
        var beams = new List<string>();
        foreach (BeamRecord b in m.Beams)
        {
            if (b.Dressing == null || b.Dressing.Count == 0) continue;
            var entries = new List<string>();
            foreach (DressingColorEntry e in b.Dressing)
                entries.Add($"{e.Key.Face}:{e.Key.SlotMm}:{e.Key.Kind}={e.Color.Group}/{e.Color.Swatch}");
            entries.Sort(StringComparer.Ordinal);
            beams.Add($"beam {b.PartCode} [{string.Join(", ", entries)}]");
        }
        beams.Sort(StringComparer.Ordinal);
        lines.AddRange(beams);
        var panels = new List<string>();
        foreach (PanelRecord p in m.Panels)
            panels.Add($"panel {(byte)p.Axis}{(p.SideMinus ? "-" : "+")}={p.Color.Group}/{p.Color.Swatch}");
        panels.Sort(StringComparer.Ordinal);
        lines.AddRange(panels);
        lines.Add($"beams={m.Beams.Count} panels={m.Panels.Count}");
        return string.Join("\n", lines);
    }

    static string GeometryDiff(ConfigurationModel a, ConfigurationModel b)
    {
        var recordsA = new HashSet<string>(Records(a));
        var recordsB = new HashSet<string>(Records(b));
        var lines = new List<string>();
        foreach (string r in recordsA)
            if (!recordsB.Contains(r)) lines.Add("source only: " + r);
        foreach (string r in recordsB)
            if (!recordsA.Contains(r)) lines.Add("restored only: " + r);
        return lines.Count == 0 ? "(no record differs)" : string.Join("\n", lines);
    }

    static List<string> Records(ConfigurationModel m)
    {
        var list = new List<string>();
        foreach (BeamRecord b in m.Beams)
            list.Add($"beam {b.PartCode} @ {b.XMm},{b.YMm},{b.ZMm} o{b.OrientIndex} colours={(b.Dressing != null ? b.Dressing.Count : 0)}");
        foreach (PanelRecord p in m.Panels)
            list.Add($"panel @ {p.XMm},{p.YMm},{p.ZMm} {p.Axis}{(p.SideMinus ? "-" : "+")} colour={p.Color}");
        return list;
    }

    static string MaterialName(Component part)
    {
        if (part == null) return "(destroyed)";
        var renderer = part.GetComponentInChildren<Renderer>();
        return renderer != null && renderer.sharedMaterial != null ? renderer.sharedMaterial.name : "(no material)";
    }

    static string MaterialName(GameObject go) => go != null ? MaterialName(go.transform) : "(destroyed)";

    static void RestorePref(string key, bool existed, string value)
    {
        if (existed)
            PlayerPrefs.SetString(key, value);
        else
            PlayerPrefs.DeleteKey(key);
    }

    static bool FeetStayBlack()
    {
        GameObject root = GameObject.Find("FinishRoot");
        if (root == null) return false;
        bool any = false;
        foreach (Transform child in root.transform)
        {
            if (!child.gameObject.activeInHierarchy || child.name != "Foot") continue;
            any = true;
            if (MaterialName(child) != "FinishFoot_Black") return false;
        }
        return any;
    }

    static IEnumerator Wait()
    {
        yield return new WaitForSecondsRealtime(PollWaitSeconds);
        yield return null;
    }

    static IEnumerator Frames(int count)
    {
        for (int i = 0; i < count; i++) yield return null;
    }
}
#endif
