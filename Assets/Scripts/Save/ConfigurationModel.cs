using System.Collections.Generic;

/// <summary>
/// Logical configuration data without Unity scene types, so it can be built,
/// compared and round-tripped headless. Structural records use millimetres;
/// decor records use physical metres and full quaternion/scale precision.
/// Scene conversion happens in capture/restore and DecorScene.
///
/// Addressing (per the v1 schema, see CONFIG_CODE_SCHEMA.md):
///  - PANELS are attachment-slot references: quantized slot center + the
///    slot's normal axis + side, re-resolved to a live slot on restore.
///  - BEAMS are quantized poses (integer mm + one of 24 axis-aligned
///    orientations, with a 0.1° euler escape hatch). Slot-addressing beams
///    is a v2 idea once hole indices are stable.
///  - COLOURS (extension 0x10, additive): the design's palette pair, its
///    colour groups, each panel's own colour and each coloured veneer/cap
///    addressed on its beam (<see cref="DressingKey"/>). A code without the
///    extension is a design where everything follows the palette.
/// </summary>
public sealed class ConfigurationModel
{
    public bool FinishApplied;

    /// <summary>The palette pair the design was made with (swatch codes; 0 = not recorded).</summary>
    public int BasePanelSwatch;
    public int BaseDressingSwatch;

    public readonly List<BeamRecord> Beams = new List<BeamRecord>();
    public readonly List<PanelRecord> Panels = new List<PanelRecord>();
    public readonly List<DecorRecord> Decor = new List<DecorRecord>();

    /// <summary>Colour groups: id → swatch code. Members reference the id.</summary>
    public readonly List<ColorGroupRecord> ColorGroups = new List<ColorGroupRecord>();

    /// <summary>True when the code needs the colour extension at all.</summary>
    public bool HasColorData
    {
        get
        {
            if (BasePanelSwatch != 0 || BaseDressingSwatch != 0 || ColorGroups.Count > 0)
                return true;
            foreach (BeamRecord b in Beams)
                if (b.Dressing != null && b.Dressing.Count > 0)
                    return true;
            foreach (PanelRecord p in Panels)
                if (!p.Color.IsDefault)
                    return true;
            return false;
        }
    }
}

public struct BeamRecord
{
    public int PartCode;             // PartRegistry id
    public int XMm, YMm, ZMm;        // root position, integer millimetres

    /// <summary>0–23 = axis-aligned orientation index; -1 = use euler fields.</summary>
    public int OrientIndex;
    /// <summary>Euler angles in 0.1° steps (0–3599), only when OrientIndex is -1.</summary>
    public int EulerXDeci, EulerYDeci, EulerZDeci;

    /// <summary>Coloured veneers/caps on this beam; null or empty = all follow the palette.</summary>
    public List<DressingColorEntry> Dressing;
}

/// <summary>Slot plane normal, snapped to a world axis.</summary>
public enum SlotAxis : byte
{
    PlusX = 0, MinusX = 1,
    PlusY = 2, MinusY = 3,   // lying panels (shelf / floor)
    PlusZ = 4, MinusZ = 5
}

public struct PanelRecord
{
    public int XMm, YMm, ZMm;        // panel board center, integer millimetres
    public SlotAxis Axis;            // slot normal axis
    public bool SideMinus;           // true = panel sits on the -normal side

    /// <summary>The panel's own colour; default = follows the palette.</summary>
    public PartColor Color;
}
