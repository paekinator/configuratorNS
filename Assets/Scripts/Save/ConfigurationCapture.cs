using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Scene → <see cref="ConfigurationModel"/>. Collection rules are identical
/// to <c>BuildHistory.ReadScene</c> (the undo system): placed beams are the
/// roots that carry <see cref="BeamConnections"/> with a valid part-id name,
/// panels are <see cref="PanelInstance"/> objects, ghosts are excluded by
/// layer. Positions become integer millimetres via <see cref="NeospaceUnits"/>;
/// rotations quantize through <see cref="PoseQuantizer"/>.
/// </summary>
public static class ConfigurationCapture
{
    static readonly HashSet<Transform> Roots = new HashSet<Transform>();

    public static ConfigurationModel Capture(BuildController build) => Capture(build, null);

    /// <summary>
    /// Capture the scene, or only one module of it.
    ///
    /// Passing a module is how "Add a Block" takes ONE structure out of a
    /// scene holding several, instead of every scattered part in it. The
    /// module decides membership on both sides — its frames and the panels
    /// seated in them — so a panel can never be captured away from the frames
    /// that hold it, or left behind by them. The decor attached to those
    /// supports comes too, so the design carries its own furnishings.
    ///
    /// Null captures everything, which is what saving a project does.
    /// </summary>
    public static ConfigurationModel Capture(BuildController build, ModuleSolver.Module only)
    {
        var model = new ConfigurationModel();
        int ghostMask = build != null ? build.ghostLayerMask.value : 0;

        HashSet<Transform> allowedFrames = null;
        HashSet<PanelInstance> allowedPanels = null;
        // The supports a module capture actually recorded — its decor
        // membership is decided against these, so a frame the capture skipped
        // cannot bring its furnishings along.
        List<Transform> supports = null;
        if (only != null)
        {
            allowedFrames = new HashSet<Transform>(only.Frames);
            allowedPanels = new HashSet<PanelInstance>(only.Panels);
            supports = new List<Transform>();
        }

        Roots.Clear();
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
        {
            if (conn == null)
                continue;
            if (allowedFrames != null && !allowedFrames.Contains(conn.transform.root))
                continue;
            Transform root = conn.transform.root;
            if (root == null || (ghostMask & (1 << root.gameObject.layer)) != 0)
                continue;
            if (!Roots.Add(root))
                continue;

            string partId = StructureClipboard.CleanPartId(root.name);
            if (partId == null)
                continue;

            if (!PartRegistry.TryGetCode(partId, out int code))
            {
                throw new System.InvalidOperationException(
                    $"Part '{partId}' is missing from the save catalogue. The piece was not saved; " +
                    "update the part registry before saving this build.");
            }

            var record = new BeamRecord
            {
                PartCode = code,
                XMm = ToMm(root.position.x),
                YMm = ToMm(root.position.y),
                ZMm = ToMm(root.position.z)
            };

            if (PoseQuantizer.TryGetOrientationIndex(root.rotation, out int index))
            {
                record.OrientIndex = index;
            }
            else
            {
                record.OrientIndex = -1;
                PoseQuantizer.ToEulerDeci(root.rotation,
                    out record.EulerXDeci, out record.EulerYDeci, out record.EulerZDeci);
            }

            PartColorTag colors = root.GetComponent<PartColorTag>();
            if (colors != null && colors.dressing != null && colors.dressing.Count > 0)
                record.Dressing = colors.DressingSnapshot();

            model.Beams.Add(record);
            supports?.Add(root);
        }

        foreach (PanelInstance pi in Object.FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
        {
            if (pi == null || (ghostMask & (1 << pi.gameObject.layer)) != 0)
                continue;
            if (allowedPanels != null && !allowedPanels.Contains(pi))
                continue;

            model.Panels.Add(new PanelRecord
            {
                XMm = ToMm(pi.transform.position.x),
                YMm = ToMm(pi.transform.position.y),
                ZMm = ToMm(pi.transform.position.z),
                Axis = PoseQuantizer.ToSlotAxis(pi.transform.forward),
                SideMinus = pi.side < 0,
                Color = PartColorTag.PanelColorOf(pi.gameObject)
            });
            supports?.Add(pi.transform);
        }

        model.FinishApplied = AnyFinishVisible();
        CaptureColors(model, wholeScene: only == null);

        // Decor travels with what it sits on. A whole-scene capture (a
        // project) takes every furnishing in the room. A module capture takes
        // the decor attached to this module's frames and panels, and whatever
        // is stacked on that decor — DecorScene.AttachedIds is the one
        // membership rule — so a saved design brings its own furnishings when
        // it is placed in Space, while free decor elsewhere in the room stays
        // where it is.
        List<DecorRecord> decor = DecorScene.Capture();
        if (only == null)
        {
            model.Decor.AddRange(decor);
        }
        else
        {
            HashSet<string> attached = DecorScene.AttachedIds(decor, DecorScene.SurfaceIds(supports), null);
            foreach (DecorRecord record in decor)
                if (attached.Contains(record.InstanceId))
                    model.Decor.Add(record);
        }

        if (only != null)
            MoveToOwnOrigin(model);

        return model;
    }

    /// <summary>
    /// The colour state that belongs to the design. A whole-scene capture
    /// (a project, a shared code) carries the palette pair it was designed
    /// with and every colour group, so it opens looking the same elsewhere.
    /// A MODULE capture (a block) is a thing, not a scene: it carries only
    /// the groups its own parts reference and no palette — a block stamped
    /// into another design must not repaint that design.
    /// </summary>
    static void CaptureColors(ConfigurationModel model, bool wholeScene)
    {
        if (wholeScene)
        {
            model.BasePanelSwatch = FinishStyle.CodeOf(FinishStyle.PanelSwatchId);
            model.BaseDressingSwatch = FinishStyle.CodeOf(FinishStyle.DressingSwatchId);
            model.ColorGroups.AddRange(PartColorGroups.Snapshot());
            return;
        }

        var referenced = new HashSet<int>();
        foreach (BeamRecord b in model.Beams)
            if (b.Dressing != null)
                foreach (DressingColorEntry e in b.Dressing)
                    if (e.Color.Group > 0)
                        referenced.Add(e.Color.Group);
        foreach (PanelRecord p in model.Panels)
            if (p.Color.Group > 0)
                referenced.Add(p.Color.Group);

        foreach (ColorGroupRecord g in PartColorGroups.Snapshot())
            if (referenced.Contains(g.Group))
                model.ColorGroups.Add(g);
    }

    /// <summary>
    /// Rewrite a captured module's positions so they are measured from the
    /// module's own corner instead of the centre of the world.
    ///
    /// A block is a THING, not a place. Without this, building the same wall
    /// twice in different spots saves two blocks that are identical in every
    /// way but share no description: one reads "posts at 968 and 1848", the
    /// other "posts at 2552 and 3608". They would sit in the library as
    /// look-alike duplicates, cache two masters for one shape, embed twice
    /// into a space code, and give two people the same shelf under different
    /// codes. Measured from its own corner, both read "posts at 0 and 880".
    ///
    /// Only applied to a MODULE capture. A whole-scene capture is a project,
    /// and a project is a scene: where things stand is the point of it.
    ///
    /// Two rules make this safe:
    ///
    ///   X and Z only. Height is not position — it is part of what the block
    ///   is. Dropping a wall-hung module to the floor because nothing below
    ///   it was captured would change the object, and the ground-contact test
    ///   that decides which posts get feet reads the same Y.
    ///
    ///   The shift is a whole number of 88 mm modules. Everything sits on that
    ///   lattice — every part in a real scene measures an exact multiple of it
    ///   — and shifting by anything else would leave every part BETWEEN grid
    ///   points, connected to nothing. Flooring to the module below also keeps
    ///   two identical modules identical even if they were somehow off-lattice,
    ///   since both carry the same sub-module remainder.
    ///
    /// The module's decor moves with it: its world position is metres from
    /// the same origin the beams are measured from, and its geometric surface
    /// locator names the beam or panel by world millimetres, so both take the
    /// same shift. Height and the local attachment pose are left alone.
    /// </summary>
    static void MoveToOwnOrigin(ConfigurationModel model)
    {
        if (model.Beams.Count == 0 && model.Panels.Count == 0)
            return;

        int minX = int.MaxValue, minZ = int.MaxValue;
        foreach (BeamRecord b in model.Beams)
        {
            minX = Mathf.Min(minX, b.XMm);
            minZ = Mathf.Min(minZ, b.ZMm);
        }
        foreach (PanelRecord p in model.Panels)
        {
            minX = Mathf.Min(minX, p.XMm);
            minZ = Mathf.Min(minZ, p.ZMm);
        }

        int shiftX = ModuleFloor(minX);
        int shiftZ = ModuleFloor(minZ);
        if (shiftX == 0 && shiftZ == 0)
            return;

        for (int i = 0; i < model.Beams.Count; i++)
        {
            BeamRecord b = model.Beams[i];
            b.XMm -= shiftX;
            b.ZMm -= shiftZ;
            model.Beams[i] = b;
        }

        for (int i = 0; i < model.Panels.Count; i++)
        {
            PanelRecord p = model.Panels[i];
            p.XMm -= shiftX;
            p.ZMm -= shiftZ;
            model.Panels[i] = p;
        }

        foreach (DecorRecord d in model.Decor)
        {
            d.X -= shiftX / 1000f;
            d.Z -= shiftZ / 1000f;
            d.SurfaceId = DecorSurface.ShiftIdentity(d.SurfaceId, -shiftX, -shiftZ);
        }
    }

    /// <summary>
    /// The largest whole number of modules at or below <paramref name="mm"/>.
    /// Floor rather than truncate: truncation rounds toward zero, so a part
    /// at -176 mm would shift by -88 and land at -88 instead of 0, and the
    /// same module built left of the origin would not match itself built
    /// right of it.
    /// </summary>
    public static int ModuleFloor(int mm)
    {
        int module = Mathf.RoundToInt(CatalogueData.ModuleMm);
        return Mathf.FloorToInt(mm / (float)module) * module;
    }

    /// <summary>
    /// Finish state is the FinishController toggle (the generative veneer/cap
    /// dressing). The old pre-baked strip system it replaced never populated
    /// its strip lists, so reading those always said "off" and saved codes
    /// silently dropped the finish.
    /// </summary>
    static bool AnyFinishVisible()
    {
        return FinishController.Instance != null && FinishController.Instance.IsOn;
    }

    static int ToMm(float worldUnits) =>
        Mathf.RoundToInt(NeospaceUnits.ToMm(worldUnits));
}
