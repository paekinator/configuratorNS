using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;

/// <summary>
/// Where a part's colour choice lives in the scene.
///
/// On a PANEL object it is the panel's own <see cref="PartColor"/>. On a
/// FRAME ROOT it is the list of coloured dressing parts hosted by that frame
/// (each addressed by its <see cref="DressingKey"/>), plus an optional
/// whole-frame entry that every part without its own entry falls back to.
///
/// The tag is deliberately data-only so it survives everything that strips
/// behaviour off parts: Space piece freezing and the merge's visual copies
/// keep it (with group colours baked in, see <see cref="FreezeResolved"/>),
/// history snapshots and configuration codes copy its content out and back.
///
/// Every edit goes through the static setters, which bump <see cref="Version"/>
/// and raise <see cref="Changed"/> so the panel and dressing restylers repaint.
/// </summary>
public sealed class PartColorTag : MonoBehaviour
{
    /// <summary>Bumped on every colour edit anywhere in the scene.</summary>
    public static int Version { get; private set; } = 1;

    /// <summary>Raised after colour edits (batched edits raise it once via <see cref="NotifyChanged"/>).</summary>
    public static event Action Changed;

    /// <summary>The colour of this object when it is a panel.</summary>
    public PartColor panel;

    /// <summary>Coloured dressing parts when this object is a frame root.</summary>
    public List<DressingColorEntry> dressing = new List<DressingColorEntry>();

    public bool IsEmpty => panel.IsDefault && (dressing == null || dressing.Count == 0);

    // ------------------------------------------------------------------
    // Lookup
    // ------------------------------------------------------------------

    public static PartColorTag Get(GameObject go) => go != null ? go.GetComponent<PartColorTag>() : null;
    public static PartColorTag Get(Transform t) => t != null ? t.GetComponent<PartColorTag>() : null;

    public static PartColorTag Ensure(GameObject go)
    {
        var tag = go.GetComponent<PartColorTag>();
        if (tag == null)
            tag = go.AddComponent<PartColorTag>();
        if (tag.dressing == null)
            tag.dressing = new List<DressingColorEntry>();
        return tag;
    }

    public static PartColor PanelColorOf(GameObject go)
    {
        PartColorTag tag = Get(go);
        return tag != null ? tag.panel : default;
    }

    /// <summary>The exact entry for this part, else the frame's whole-frame entry, else default.</summary>
    public static PartColor DressingColorOf(Transform host, in DressingKey key)
    {
        PartColorTag tag = Get(host);
        return tag != null ? tag.Lookup(key) : default;
    }

    public PartColor Lookup(in DressingKey key)
    {
        if (dressing == null)
            return default;
        PartColor whole = default;
        bool hasWhole = false;
        for (int i = 0; i < dressing.Count; i++)
        {
            DressingColorEntry e = dressing[i];
            if (e.Key.Equals(key))
                return e.Color;
            if (e.Key.IsWholeFrame)
            {
                whole = e.Color;
                hasWhole = true;
            }
        }
        return hasWhole ? whole : default;
    }

    /// <summary>True when the frame root carries any colour (its own or per part).</summary>
    public static bool HasDressingColors(Transform host)
    {
        PartColorTag tag = Get(host);
        return tag != null && tag.dressing != null && tag.dressing.Count > 0;
    }

    /// <summary>Sorted copy of the frame's entries (canonical order for codes and signatures).</summary>
    public List<DressingColorEntry> DressingSnapshot()
    {
        var copy = dressing != null ? new List<DressingColorEntry>(dressing) : new List<DressingColorEntry>();
        copy.Sort((a, b) => a.Key.CompareTo(b.Key));
        return copy;
    }

    // ------------------------------------------------------------------
    // Edits
    // ------------------------------------------------------------------

    public static void SetPanelColor(GameObject go, PartColor color, bool notify = true)
    {
        if (go == null)
            return;
        PartColorTag tag = Get(go);
        if (tag == null)
        {
            if (color.IsDefault)
                return;
            tag = Ensure(go);
        }
        if (tag.panel.Equals(color))
            return;
        tag.panel = color;
        if (notify)
            Touch();
    }

    /// <summary>
    /// Colour one dressing part. A default colour removes the part's own
    /// entry, so it falls back to the frame's whole-frame colour or the
    /// palette.
    /// </summary>
    public static void SetDressingColor(Transform host, in DressingKey key, PartColor color, bool notify = true)
    {
        if (host == null)
            return;
        PartColorTag tag = Get(host);
        if (tag == null)
        {
            if (color.IsDefault)
                return;
            tag = Ensure(host.gameObject);
        }
        if (tag.SetEntry(key, color) && notify)
            Touch();
    }

    /// <summary>
    /// Colour everything on the frame: per-part entries are dropped and the
    /// whole-frame entry set (or removed, for the default colour).
    /// </summary>
    public static void SetWholeFrameColor(Transform host, PartColor color, bool notify = true)
    {
        if (host == null)
            return;
        PartColorTag tag = Get(host);
        if (tag == null)
        {
            if (color.IsDefault)
                return;
            tag = Ensure(host.gameObject);
        }
        bool changed = tag.dressing.Count > 0;
        tag.dressing.Clear();
        if (!color.IsDefault)
        {
            tag.dressing.Add(new DressingColorEntry { Key = DressingKey.WholeFrame, Color = color });
            changed = true;
        }
        if (changed && notify)
            Touch();
    }

    /// <summary>Replace the frame's entries wholesale (restore paths). Null or empty clears them.</summary>
    public static void SetDressing(Transform host, List<DressingColorEntry> entries, bool notify = false)
    {
        if (host == null)
            return;
        PartColorTag tag = Get(host);
        bool any = entries != null && entries.Count > 0;
        if (tag == null)
        {
            if (!any)
                return;
            tag = Ensure(host.gameObject);
        }
        tag.dressing.Clear();
        if (any)
            tag.dressing.AddRange(entries);
        if (notify)
            Touch();
    }

    bool SetEntry(in DressingKey key, PartColor color)
    {
        for (int i = 0; i < dressing.Count; i++)
        {
            if (!dressing[i].Key.Equals(key))
                continue;
            if (color.IsDefault)
            {
                dressing.RemoveAt(i);
                return true;
            }
            if (dressing[i].Color.Equals(color))
                return false;
            dressing[i] = new DressingColorEntry { Key = key, Color = color };
            return true;
        }
        if (color.IsDefault)
            return false;
        dressing.Add(new DressingColorEntry { Key = key, Color = color });
        return true;
    }

    /// <summary>Signal the end of a batch of silent edits (notify: false).</summary>
    public static void NotifyChanged() => Touch();

    static void Touch()
    {
        Version++;
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------
    // Frozen copies
    // ------------------------------------------------------------------

    /// <summary>
    /// Bake group colours into explicit swatches. A frozen Space piece has
    /// no group table of its own (the space's table belongs to whatever is
    /// being built), so its parts must carry the colour they resolved to
    /// when the piece was prepared. Parts on the palette stay on the
    /// palette: they keep following the space's colour scheme.
    /// </summary>
    public void FreezeResolved()
    {
        panel = Baked(panel);
        if (dressing == null)
            return;
        for (int i = 0; i < dressing.Count; i++)
        {
            DressingColorEntry e = dressing[i];
            e.Color = Baked(e.Color);
            dressing[i] = e;
        }
    }

    static PartColor Baked(PartColor color) =>
        color.Group > 0 ? PartColor.Of(PartColorGroups.Resolve(color)) : color;

    public static void FreezeAll(GameObject root)
    {
        if (root == null)
            return;
        foreach (PartColorTag tag in root.GetComponentsInChildren<PartColorTag>(true))
            tag.FreezeResolved();
    }

    /// <summary>Copy another tag's content (visual copies made by the Space merge).</summary>
    public void CopyFrom(PartColorTag other)
    {
        if (other == null)
            return;
        panel = other.panel;
        dressing.Clear();
        if (other.dressing != null)
            dressing.AddRange(other.dressing);
    }

    // ------------------------------------------------------------------
    // Group membership (live build only)
    // ------------------------------------------------------------------

    /// <summary>
    /// Every live part in a colour group: panels, frames coloured as a
    /// whole, and individually coloured veneers/caps (as host + address, so
    /// members count even while the finish is switched off). Ghosts and
    /// frozen Space pieces are not members.
    /// </summary>
    public static void GroupMembers(int group, List<GameObject> panels, List<Transform> wholeFrames,
        List<(Transform Host, DressingKey Key)> parts)
    {
        if (group <= 0)
            return;
        int ghostMask = GhostMask();
        foreach (PartColorTag tag in FindObjectsByType<PartColorTag>(FindObjectsSortMode.None))
        {
            if (tag == null || !tag.gameObject.activeInHierarchy)
                continue;
            if ((ghostMask & (1 << tag.gameObject.layer)) != 0)
                continue;
            if (tag.GetComponentInParent<SpaceInstance>() != null)
                continue;

            if (tag.GetComponent<PanelInstance>() != null)
            {
                if (tag.panel.Group == group)
                    panels.Add(tag.gameObject);
                continue;
            }
            if (tag.dressing == null)
                continue;
            foreach (DressingColorEntry e in tag.dressing)
            {
                if (e.Color.Group != group)
                    continue;
                if (e.Key.IsWholeFrame)
                    wholeFrames.Add(tag.transform);
                else
                    parts.Add((tag.transform, e.Key));
            }
        }
    }

    /// <summary>How many live parts a colour group has (a whole frame counts once).</summary>
    public static int CountGroupMembers(int group)
    {
        var panels = new List<GameObject>();
        var frames = new List<Transform>();
        var parts = new List<(Transform Host, DressingKey Key)>();
        GroupMembers(group, panels, frames, parts);
        return panels.Count + frames.Count + parts.Count;
    }

    static int GhostMask()
    {
        var build = FindFirstObjectByType<BuildController>();
        return build != null ? build.ghostLayerMask.value : 0;
    }

    // ------------------------------------------------------------------
    // Scene-wide
    // ------------------------------------------------------------------

    /// <summary>
    /// Drop every part colour in the live build (ghosts and Space instances
    /// untouched) so everything follows the palette again. Returns how many
    /// parts changed. The caller records the undo step.
    /// </summary>
    public static int ClearAll(int ghostLayerMask)
    {
        int cleared = 0;
        foreach (PartColorTag tag in FindObjectsByType<PartColorTag>(FindObjectsSortMode.None))
        {
            if (tag == null || tag.IsEmpty)
                continue;
            if ((ghostLayerMask & (1 << tag.gameObject.layer)) != 0)
                continue;
            if (tag.GetComponentInParent<SpaceInstance>() != null)
                continue;
            tag.panel = default;
            tag.dressing.Clear();
            cleared++;
        }
        if (cleared > 0)
            Touch();
        return cleared;
    }

    /// <summary>
    /// Colour breakdown of the live build for the quote request: panels and
    /// dressing parts per colour, and each group with its members. Empty
    /// when nothing carries its own colour.
    /// </summary>
    public static string DescribeScene(int ghostLayerMask)
    {
        var panelCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var groupPanels = new SortedDictionary<int, int>();
        bool anyOwn = false;
        foreach (PanelInstance pi in FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
        {
            if (pi == null || !pi.gameObject.activeInHierarchy)
                continue;
            if ((ghostLayerMask & (1 << pi.gameObject.layer)) != 0)
                continue;
            PartColor c = PanelColorOf(pi.gameObject);
            anyOwn |= !c.IsDefault;
            Count(panelCounts, PanelLabel(PartColorGroups.Resolve(c)));
            if (c.Group > 0)
                Count(groupPanels, c.Group);
        }

        var dressingCounts = new SortedDictionary<string, int>(StringComparer.Ordinal);
        var groupDressing = new SortedDictionary<int, int>();
        if (FinishController.Instance != null)
            anyOwn |= FinishController.Instance.CollectDressingColors(dressingCounts, groupDressing);

        if (!anyOwn && PartColorGroups.Count == 0)
            return string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine("PART COLOURS");
        if (panelCounts.Count > 0)
            sb.AppendLine("Panels: " + Join(panelCounts));
        if (dressingCounts.Count > 0)
            sb.AppendLine("Veneers and caps: " + Join(dressingCounts));
        foreach (KeyValuePair<int, int> g in PartColorGroups.All)
        {
            groupPanels.TryGetValue(g.Key, out int panels);
            groupDressing.TryGetValue(g.Key, out int parts);
            // "Colour group N" first, so a supplier's system can match on it;
            // the designer's name follows when there is one.
            string name = PartColorGroups.NameOf(g.Key);
            string named = name == "Group " + g.Key ? string.Empty : $" \"{name}\"";
            sb.AppendLine($"Colour group {g.Key}{named}: {FinishStyle.LabelOf(g.Value)} · {panels} panel{(panels == 1 ? "" : "s")}, {parts} veneer/cap part{(parts == 1 ? "" : "s")}");
        }
        sb.AppendLine("Grouped parts are ordered in one colour; recolouring the group in the configurator recolours all of them.");
        return sb.ToString().TrimEnd();
    }

    static string PanelLabel(int swatchCode) =>
        swatchCode > 0 ? FinishStyle.LabelOf(swatchCode) : FinishStyle.PanelSwatch.Label + " (palette)";

    static void Count<TKey>(SortedDictionary<TKey, int> counts, TKey key)
    {
        counts.TryGetValue(key, out int n);
        counts[key] = n + 1;
    }

    static string Join(SortedDictionary<string, int> counts)
    {
        var parts = new List<string>(counts.Count);
        foreach (KeyValuePair<string, int> pair in counts)
            parts.Add($"{pair.Value} x {pair.Key}");
        return string.Join(", ", parts);
    }
}
