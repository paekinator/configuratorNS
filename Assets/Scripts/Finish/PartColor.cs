using System;
using System.Collections.Generic;
using System.Globalization;

/// <summary>
/// The colour choice of ONE part — a panel, or one veneer / cap on a frame:
/// a colour group, an explicit swatch/custom RGB, or neither ("follow the palette").
///
/// Plain integers only. The same value travels unchanged through history
/// snapshots, configuration codes (0x10 plus optional RGB extension 0x12)
/// and frozen Space pieces. Swatch numbers are permanent
/// <see cref="FinishStyle.Swatch.Code"/>s or self-contained tagged RGB values;
/// 0 always means "not set".
/// </summary>
[Serializable]
public struct PartColor : IEquatable<PartColor>
{
    /// <summary>Self-contained opaque RGB identity: 0x01000000 | 0xRRGGBB. Never a device-local palette index.</summary>
    public const int CustomRgbFlag = 0x01000000;

    public static bool IsCustomSwatch(int code) => code >= CustomRgbFlag && code <= 0x01FFFFFF;

    /// <summary>Accepts six hexadecimal RGB digits, optionally prefixed with #. Alpha is deliberately unsupported.</summary>
    public static bool TryCustomSwatch(string hex, out int code)
    {
        code = 0;
        if (string.IsNullOrWhiteSpace(hex)) return false;
        string text = hex.Trim();
        if (text.StartsWith("#", StringComparison.Ordinal)) text = text.Substring(1);
        if (text.Length != 6 || !int.TryParse(text, NumberStyles.AllowHexSpecifier,
                CultureInfo.InvariantCulture, out int rgb)) return false;
        code = CustomRgbFlag | rgb;
        return true;
    }

    /// <summary>Colour group id (1-based); 0 = not grouped.</summary>
    public int Group;

    /// <summary>Permanent swatch or tagged custom RGB identity; 0 = the palette default for the part's role.</summary>
    public int Swatch;

    public bool IsDefault => Group == 0 && Swatch == 0;

    public static PartColor Default => default;
    public static PartColor Of(int swatch) => new PartColor { Swatch = swatch };
    public static PartColor InGroup(int group) => new PartColor { Group = group };

    public bool Equals(PartColor other) => Group == other.Group && Swatch == other.Swatch;
    public override bool Equals(object obj) => obj is PartColor other && Equals(other);
    public override int GetHashCode() => unchecked(Group * 397 ^ Swatch);
    public override string ToString() => Group > 0 ? $"group {Group}" : Swatch > 0 ? $"swatch {Swatch}" : "palette";
}

/// <summary>What a dressing part is; part of its address on the frame.</summary>
public enum DressingKind : byte
{
    Veneer = 1,
    CapSide = 2,
    CapEnd = 3,
    Foot = 4
}

/// <summary>
/// The stable address of one veneer or cap ON ITS FRAME. Finish parts are
/// regenerated wholesale whenever the structure changes, so a colour cannot
/// live on the generated object — it lives on the frame root, keyed by
/// where the planner puts the part: the channel face (in the planner's face
/// order, which follows the frame's own axes), the position along the frame
/// axis measured from the frame centre in whole millimetres, and the kind.
/// <see cref="AnyFace"/> is the wildcard: "everything on this frame".
/// </summary>
[Serializable]
public struct DressingKey : IEquatable<DressingKey>, IComparable<DressingKey>
{
    public const byte AnyFace = 255;

    public byte Face;
    public int SlotMm;
    public byte Kind;

    public bool IsWholeFrame => Face == AnyFace;

    public static DressingKey WholeFrame => new DressingKey { Face = AnyFace };

    public static DressingKey Make(int face, float slotMm, DressingKind kind) => new DressingKey
    {
        Face = (byte)face,
        SlotMm = (int)Math.Round(slotMm),
        Kind = (byte)kind
    };

    public bool Equals(DressingKey other) => Face == other.Face && SlotMm == other.SlotMm && Kind == other.Kind;
    public override bool Equals(object obj) => obj is DressingKey other && Equals(other);
    public override int GetHashCode() => unchecked((Face * 397 ^ SlotMm) * 31 + Kind);

    public int CompareTo(DressingKey other)
    {
        int c = Face.CompareTo(other.Face); if (c != 0) return c;
        c = SlotMm.CompareTo(other.SlotMm); if (c != 0) return c;
        return Kind.CompareTo(other.Kind);
    }

    public override string ToString() => IsWholeFrame ? "whole frame" : $"face {Face} @ {SlotMm} mm ({(DressingKind)Kind})";
}

/// <summary>One coloured dressing part on a frame.</summary>
[Serializable]
public struct DressingColorEntry
{
    public DressingKey Key;
    public PartColor Color;
}

/// <summary>
/// A colour group as stored: its id, the swatch every member wears, and the
/// name its designer gave it (empty = "Group N"). The name is what a customer
/// sees when they recolour a placed design: "Doors" says what will change,
/// "Group 2" does not.
/// </summary>
[Serializable]
public struct ColorGroupRecord
{
    public int Group;
    public int Swatch;
    public string Name;

    public string DisplayName => string.IsNullOrEmpty(Name) ? "Group " + Group : Name;
}

/// <summary>
/// The colour groups of the design being built: group id → swatch code.
/// A designer puts veneers and panels into a group so they always share one
/// colour; whoever opens the design later recolours the whole group at once
/// by changing that one swatch. The table is design state — it is captured
/// into configuration codes and undo snapshots, and replaced when a design
/// is loaded — not a device preference.
/// </summary>
public static class PartColorGroups
{
    /// <summary>Sanity cap for stored group ids (codes with more are corrupt).</summary>
    public const int MaxGroupId = 4096;

    /// <summary>Longest name a group may carry, in characters.</summary>
    public const int MaxNameLength = 40;

    static readonly SortedDictionary<int, int> _swatchByGroup = new SortedDictionary<int, int>();

    /// <summary>Custom names, only for groups that have one.</summary>
    static readonly Dictionary<int, string> _nameByGroup = new Dictionary<int, string>();

    /// <summary>Raised after any change to the table (create, recolour, remove, replace).</summary>
    public static event Action Changed;

    /// <summary>Bumped on every change; cheap to compare in pollers.</summary>
    public static int Version { get; private set; } = 1;

    public static int Count => _swatchByGroup.Count;

    public static IEnumerable<KeyValuePair<int, int>> All => _swatchByGroup;

    public static bool Exists(int group) => group > 0 && _swatchByGroup.ContainsKey(group);

    public static bool TryGetSwatch(int group, out int swatch)
    {
        if (group > 0 && _swatchByGroup.TryGetValue(group, out swatch))
            return true;
        swatch = 0;
        return false;
    }

    public static int SwatchOf(int group) => TryGetSwatch(group, out int swatch) ? swatch : 0;

    /// <summary>The group's name as shown: its custom name, else "Group N".</summary>
    public static string NameOf(int group) =>
        _nameByGroup.TryGetValue(group, out string name) && !string.IsNullOrEmpty(name)
            ? name
            : "Group " + group;

    /// <summary>
    /// Name a group, or clear its name with an empty string. Whitespace is
    /// trimmed and the name is cut to <see cref="MaxNameLength"/>; a group
    /// that does not exist cannot be named.
    /// </summary>
    public static bool Rename(int group, string name)
    {
        if (!_swatchByGroup.ContainsKey(group))
            return false;
        string clean = Clean(name);
        _nameByGroup.TryGetValue(group, out string current);
        if (string.Equals(clean ?? string.Empty, current ?? string.Empty, StringComparison.Ordinal))
            return false;
        if (clean == null)
            _nameByGroup.Remove(group);
        else
            _nameByGroup[group] = clean;
        Touch();
        return true;
    }

    static string Clean(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            return null;
        string trimmed = name.Trim();
        return trimmed.Length > MaxNameLength ? trimmed.Substring(0, MaxNameLength) : trimmed;
    }

    /// <summary>Create the group if needed and give it this swatch.</summary>
    public static void Set(int group, int swatch)
    {
        if (group <= 0 || group > MaxGroupId)
            throw new ArgumentOutOfRangeException(nameof(group));
        if (_swatchByGroup.TryGetValue(group, out int current) && current == swatch)
            return;
        _swatchByGroup[group] = swatch;
        Touch();
    }

    /// <summary>A new group with the lowest free id, wearing <paramref name="swatch"/>.</summary>
    public static int Create(int swatch)
    {
        int id = 1;
        while (_swatchByGroup.ContainsKey(id))
            id++;
        _swatchByGroup[id] = swatch;
        Touch();
        return id;
    }

    public static bool Remove(int group)
    {
        if (!_swatchByGroup.Remove(group))
            return false;
        _nameByGroup.Remove(group);
        Touch();
        return true;
    }

    public static void Clear()
    {
        if (_swatchByGroup.Count == 0)
            return;
        _swatchByGroup.Clear();
        _nameByGroup.Clear();
        Touch();
    }

    public static List<ColorGroupRecord> Snapshot()
    {
        var list = new List<ColorGroupRecord>(_swatchByGroup.Count);
        foreach (KeyValuePair<int, int> pair in _swatchByGroup)
        {
            _nameByGroup.TryGetValue(pair.Key, out string name);
            list.Add(new ColorGroupRecord { Group = pair.Key, Swatch = pair.Value, Name = name });
        }
        return list;
    }

    /// <summary>Replace the whole table (loading a design, undo, redo).</summary>
    public static void Restore(IEnumerable<ColorGroupRecord> groups)
    {
        var next = new SortedDictionary<int, int>();
        var nextNames = new Dictionary<int, string>();
        if (groups != null)
            foreach (ColorGroupRecord g in groups)
            {
                if (g.Group <= 0 || g.Group > MaxGroupId)
                    continue;
                next[g.Group] = g.Swatch;
                string clean = Clean(g.Name);
                if (clean != null)
                    nextNames[g.Group] = clean;
            }

        bool same = next.Count == _swatchByGroup.Count && nextNames.Count == _nameByGroup.Count;
        if (same)
            foreach (KeyValuePair<int, int> pair in next)
                if (!_swatchByGroup.TryGetValue(pair.Key, out int current) || current != pair.Value)
                {
                    same = false;
                    break;
                }
        if (same)
            foreach (KeyValuePair<int, string> pair in nextNames)
                if (!_nameByGroup.TryGetValue(pair.Key, out string current) || current != pair.Value)
                {
                    same = false;
                    break;
                }
        if (same)
            return;

        _swatchByGroup.Clear();
        _nameByGroup.Clear();
        foreach (KeyValuePair<int, int> pair in next)
            _swatchByGroup[pair.Key] = pair.Value;
        foreach (KeyValuePair<int, string> pair in nextNames)
            _nameByGroup[pair.Key] = pair.Value;
        Touch();
    }

    /// <summary>
    /// Bring another design's groups in without disturbing existing ones:
    /// ids the design does not have yet are created with their swatch, ids
    /// it already has keep the design's colour (the newcomers join it).
    /// Used when a block or a copied selection is stamped into a build.
    /// </summary>
    public static void Merge(IEnumerable<ColorGroupRecord> groups)
    {
        if (groups == null)
            return;
        bool changed = false;
        foreach (ColorGroupRecord g in groups)
        {
            if (g.Group <= 0 || g.Group > MaxGroupId || _swatchByGroup.ContainsKey(g.Group))
                continue;
            _swatchByGroup[g.Group] = g.Swatch;
            string clean = Clean(g.Name);
            if (clean != null)
                _nameByGroup[g.Group] = clean;
            changed = true;
        }
        if (changed)
            Touch();
    }

    /// <summary>
    /// The swatch a part actually wears: its group's swatch when it is in a
    /// group that exists, otherwise its own explicit swatch, otherwise 0
    /// (the palette default for its role).
    /// </summary>
    public static int Resolve(in PartColor color)
    {
        if (color.Group > 0 && _swatchByGroup.TryGetValue(color.Group, out int swatch) && swatch > 0)
            return swatch;
        return color.Swatch;
    }

    static void Touch()
    {
        Version++;
        Changed?.Invoke();
    }
}
