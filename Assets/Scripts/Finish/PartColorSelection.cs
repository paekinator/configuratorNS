using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The selection of veneers and caps for colouring.
///
/// Dressing parts are deliberately NOT SelectableBeams — the marquee, the
/// move gizmo, copy and delete must never see them — so they get their own
/// small selection: a click picks one (the marquee controller's ray test
/// routes dressing hits here), Shift+click adds or removes, Esc and clicks
/// on empty space clear. Selected parts wear the shared selection material.
///
/// The finish is regenerated wholesale on every structure change, so the
/// selection remembers ADDRESSES (frame + <see cref="DressingKey"/>) and
/// re-finds its parts after a rebuild; a restyle that overwrites the
/// highlight is re-applied the same frame.
/// </summary>
public sealed class PartColorSelection : MonoBehaviour
{
    public static PartColorSelection Instance { get; private set; }

    /// <summary>Bumped whenever the selection changes (the colour popover refreshes on it).</summary>
    public static int Version { get; private set; } = 1;

    public static event Action Changed;

    public static bool HasAny => Instance != null && Instance.Count > 0;

    public static PartColorSelection Ensure(GameObject host)
    {
        var existing = host.GetComponent<PartColorSelection>();
        return existing != null ? existing : host.AddComponent<PartColorSelection>();
    }

    public static void ClearAll()
    {
        if (Instance != null)
            Instance.Clear();
    }

    struct Entry
    {
        public Transform Host;
        public DressingKey Key;
        public FinishPartRef Part;   // null while the dressing is being regenerated
    }

    readonly List<Entry> _entries = new List<Entry>();
    readonly Dictionary<Renderer, Material[]> _originals = new Dictionary<Renderer, Material[]>();
    Material _fallbackHighlight;
    int _seenParts = -1;
    int _seenStyle = -1;

    void OnEnable()
    {
        Instance = this;
    }

    void OnDisable()
    {
        ClearSilently();
        if (Instance == this)
            Instance = null;
    }

    // ------------------------------------------------------------------
    // Contents
    // ------------------------------------------------------------------

    public int Count
    {
        get
        {
            PruneDeadHosts();
            return _entries.Count;
        }
    }

    /// <summary>The selected parts that exist right now (a rebuild may be pending).</summary>
    public List<FinishPartRef> Parts
    {
        get
        {
            PruneDeadHosts();
            var list = new List<FinishPartRef>(_entries.Count);
            foreach (Entry e in _entries)
                if (e.Part != null)
                    list.Add(e.Part);
            return list;
        }
    }

    /// <summary>Distinct frames the selected parts dress.</summary>
    public List<Transform> Hosts()
    {
        PruneDeadHosts();
        var hosts = new List<Transform>();
        foreach (Entry e in _entries)
            if (e.Host != null && !hosts.Contains(e.Host))
                hosts.Add(e.Host);
        return hosts;
    }

    public bool Contains(FinishPartRef part) => part != null && IndexOf(part.Host, part.Key) >= 0;

    // ------------------------------------------------------------------
    // Edits
    // ------------------------------------------------------------------

    /// <summary>A click on a dressing part: plain click selects it alone, Shift+click toggles it.</summary>
    public void Click(FinishPartRef part, bool additive)
    {
        if (part == null)
            return;
        if (!additive)
        {
            ClearSilently();
            Add(part);
        }
        else if (Contains(part))
        {
            Remove(part);
        }
        else
        {
            Add(part);
        }
        Announce();
        Touch();
    }

    public void Add(FinishPartRef part)
    {
        if (part == null || part.Host == null || Contains(part))
            return;
        Highlight(part);
        _entries.Add(new Entry { Host = part.Host, Key = part.Key, Part = part });
    }

    public void Remove(FinishPartRef part)
    {
        if (part == null)
            return;
        int index = IndexOf(part.Host, part.Key);
        if (index < 0)
            return;
        Unhighlight(_entries[index].Part);
        _entries.RemoveAt(index);
    }

    public void Clear()
    {
        if (_entries.Count == 0)
            return;
        ClearSilently();
        Touch();
    }

    void ClearSilently()
    {
        foreach (Entry e in _entries)
            Unhighlight(e.Part);
        _entries.Clear();
        _originals.Clear();
    }

    /// <summary>
    /// Follow a selection rectangle: keep exactly the parts inside it
    /// (newcomers join, parts that left drop out), like the marquee does for
    /// frames and panels.
    /// </summary>
    public void SyncRect(HashSet<FinishPartRef> inRect)
    {
        bool changed = false;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            Entry e = _entries[i];
            if (e.Part != null && inRect.Contains(e.Part))
                continue;
            Unhighlight(e.Part);
            _entries.RemoveAt(i);
            changed = true;
        }
        foreach (FinishPartRef part in inRect)
        {
            if (Contains(part))
                continue;
            Add(part);
            changed = true;
        }
        if (changed)
            Touch();
    }

    /// <summary>
    /// Select every member of a colour group — panels and whole frames
    /// through the marquee selection, veneers and caps here — so the colour
    /// row acts on the group as a whole. Returns how many members the group
    /// has (parts whose dressing is not currently generated count but
    /// cannot be highlighted).
    /// </summary>
    public static int SelectGroup(int group)
    {
        MarqueeSelectionController marquee = MarqueeSelectionController.Instance;
        if (marquee != null)
        {
            marquee.ClearSelection();
            marquee.HideActionCard();
        }
        ClearAll();

        var panels = new List<GameObject>();
        var frames = new List<Transform>();
        var parts = new List<(Transform Host, DressingKey Key)>();
        PartColorTag.GroupMembers(group, panels, frames, parts);

        int members = 0;
        foreach (GameObject panel in panels)
        {
            if (marquee != null)
                marquee.AddToSelection(panel);
            members++;
        }
        foreach (Transform frame in frames)
        {
            if (marquee != null)
                marquee.AddToSelection(frame.gameObject);
            members++;
        }
        FinishController finish = FinishController.Instance;
        foreach ((Transform host, DressingKey key) in parts)
        {
            FinishPartRef part = finish != null ? finish.FindPart(host, key) : null;
            if (part != null && Instance != null)
                Instance.Add(part);
            members++;
        }
        Touch();

        SelectionStatus.Set(members > 0
            ? $"{PartColorGroups.NameOf(group)} selected · {members} part{(members == 1 ? "" : "s")} · pick a swatch to recolour the whole group."
            : $"{PartColorGroups.NameOf(group)} has no parts yet · select parts and add them to it.", 6f);
        return members;
    }

    /// <summary>Extend the selection to every colourable part on the frames it already touches.</summary>
    public void ExpandToHosts()
    {
        if (FinishController.Instance == null)
            return;
        var parts = new List<FinishPartRef>();
        foreach (Transform host in Hosts())
            FinishController.Instance.CollectPartsOn(host, parts);
        foreach (FinishPartRef part in parts)
            Add(part);
        Announce();
        Touch();
    }

    void Announce()
    {
        int n = Count;
        if (n == 0)
        {
            SelectionStatus.Clear();
            return;
        }
        string what = n == 1 && _entries[0].Part != null ? _entries[0].Part.Model : $"{n} veneers and caps";
        SelectionStatus.Set($"{what} selected · pick a swatch, or Shift+click / drag to select more and press Group selection · Esc deselects");
    }

    int IndexOf(Transform host, DressingKey key)
    {
        for (int i = 0; i < _entries.Count; i++)
            if (_entries[i].Host == host && _entries[i].Key.Equals(key))
                return i;
        return -1;
    }

    void PruneDeadHosts()
    {
        bool changed = false;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            if (_entries[i].Host != null)
                continue;
            _entries.RemoveAt(i);
            changed = true;
        }
        if (changed)
            Touch();
    }

    static void Touch()
    {
        Version++;
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------
    // Highlight
    // ------------------------------------------------------------------

    Material HighlightMaterial()
    {
        MarqueeSelectionController marquee = MarqueeSelectionController.Instance;
        Material mat = marquee != null ? marquee.SelectionMaterial : null;
        if (mat != null)
            return mat;
        if (_fallbackHighlight == null)
        {
            _fallbackHighlight = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            _fallbackHighlight.SetColor("_BaseColor", UIThemeController.HighlightColor);
            _fallbackHighlight.name = "PartColorSelection_Highlight";
        }
        return _fallbackHighlight;
    }

    void Highlight(FinishPartRef part)
    {
        if (part == null)
            return;
        Material mat = HighlightMaterial();
        foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || _originals.ContainsKey(r))
                continue;
            _originals[r] = r.sharedMaterials;
            Material[] mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++)
                mats[i] = mat;
            r.sharedMaterials = mats;
        }
    }

    void Unhighlight(FinishPartRef part)
    {
        if (part == null)
            return;
        foreach (Renderer r in part.GetComponentsInChildren<Renderer>(true))
        {
            if (r == null || !_originals.TryGetValue(r, out Material[] mats))
                continue;
            r.sharedMaterials = mats;
            _originals.Remove(r);
        }
    }

    void LateUpdate()
    {
        if (_entries.Count == 0)
        {
            _seenParts = FinishController.PartsVersion;
            _seenStyle = FinishController.StyleVersion;
            return;
        }
        if (_seenParts != FinishController.PartsVersion)
        {
            _seenParts = FinishController.PartsVersion;
            _seenStyle = FinishController.StyleVersion;
            Reresolve();
        }
        else if (_seenStyle != FinishController.StyleVersion)
        {
            _seenStyle = FinishController.StyleVersion;
            Rehighlight();
        }
    }

    /// <summary>The dressing was regenerated: find the new parts at the remembered addresses.</summary>
    void Reresolve()
    {
        _originals.Clear();   // the old renderers are gone
        FinishController finish = FinishController.Instance;
        for (int i = _entries.Count - 1; i >= 0; i--)
        {
            Entry e = _entries[i];
            if (e.Host == null)
            {
                _entries.RemoveAt(i);
                continue;
            }
            e.Part = finish != null ? finish.FindPart(e.Host, e.Key) : null;
            _entries[i] = e;
            if (e.Part != null)
                Highlight(e.Part);
        }
        Touch();
    }

    /// <summary>
    /// A restyle wrote the parts' true materials over the highlight: adopt
    /// them as the new originals and highlight again.
    /// </summary>
    void Rehighlight()
    {
        _originals.Clear();
        foreach (Entry e in _entries)
            Highlight(e.Part);
    }
}
