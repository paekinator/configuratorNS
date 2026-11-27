using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>The numbers that say what the physical parts may do, read from
/// Resources/Hardware/hardware-limits.json. The design assistant is told the
/// same file; this class is what actually enforces it. A missing file or
/// entry falls back to the cautious defaults passed by the caller.</summary>
public static class HardwareLimits
{
    [Serializable] sealed class Document { public float safetyFactor = 4f; public Entry[] limits = Array.Empty<Entry>(); }
    [Serializable] sealed class Entry { public string id; public float value; public string unit, status, basis, rule; }

    static Dictionary<string, Entry> _entries;

    public static void Reload() => _entries = null;

    static Dictionary<string, Entry> Entries
    {
        get
        {
            if (_entries != null) return _entries;
            _entries = new Dictionary<string, Entry>(StringComparer.Ordinal);
            try
            {
                TextAsset asset = Resources.Load<TextAsset>("Hardware/hardware-limits");
                Document document = asset != null ? JsonUtility.FromJson<Document>(asset.text) : null;
                if (document?.limits != null)
                    foreach (Entry entry in document.limits)
                        if (entry != null && !string.IsNullOrEmpty(entry.id) && !float.IsNaN(entry.value) && !float.IsInfinity(entry.value))
                            _entries[entry.id] = entry;
            }
            catch (Exception) { _entries.Clear(); }
            return _entries;
        }
    }

    public static float Get(string id, float fallback) =>
        Entries.TryGetValue(id, out Entry entry) && entry.value > 0 ? entry.value : fallback;

    /// <summary>"assumed", "measured", "confirmed" or "unknown"; "assumed" when the entry is absent.</summary>
    public static string Status(string id) =>
        Entries.TryGetValue(id, out Entry entry) && !string.IsNullOrEmpty(entry.status) ? entry.status : "assumed";

    /// <summary>Longest distance between posts for this kind of furniture.</summary>
    public static float MaxSpanMm(string kind)
    {
        switch (kind)
        {
            case "bed": case "bench": return Get("maxPeopleSpanMm", 1056f);
            case "desk": return Get("maxWorkSurfaceSpanMm", 1408f);
            default: return Get("maxShelfSpanMm", 1056f);
        }
    }
}
