using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Executable inventory/search contracts, independent of supplied production artwork.</summary>
public static class DecorLibrarySelfTest
{
    public static int RunAll(out List<string> failures)
    {
        var errors = new List<string>();
        int checks = 0;
        void Check(bool condition, string message) { checks++; if (!condition) errors.Add(message); }
        var entries = DecorLibrary.Entries;
        Check(entries.Count >= DecorLibrary.RequiredInventoryCount, "All 94 checklist families must remain catalogued.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var numbers = new HashSet<int>();
        int previous = 0;
        foreach (var entry in entries)
        {
            Check(ids.Add(entry.Id), "Duplicate asset id: " + entry.Id);
            Check(ReferenceEquals(entry, DecorLibrary.Find(entry.Id)), "Stable id does not resolve to its definition: " + entry.Id);
            if (entry.ChecklistNumber > 0)
            {
                Check(numbers.Add(entry.ChecklistNumber), "Duplicate checklist number: " + entry.ChecklistNumber);
                Check(entry.ChecklistNumber >= previous, "Inventory order must be stable.");
                previous = entry.ChecklistNumber;
            }
            Check(!string.IsNullOrWhiteSpace(entry.Name) && !string.IsNullOrWhiteSpace(entry.Category), "Unnamed/uncategorised asset: " + entry.Id);
            Check(Positive(entry.SizeMm.x) && Positive(entry.SizeMm.y) && Positive(entry.SizeMm.z), "Invalid millimetre dimensions: " + entry.Id);
            Check(entry.Placement != 0 && ((int)entry.Placement & ~7) == 0, "Invalid placement flags: " + entry.Id);
            Check(!entry.IsAvailable || !string.IsNullOrWhiteSpace(entry.PrefabResourcePath), "An available asset must map to a real resource path: " + entry.Id);
        }
        for (int i = 1; i <= 94; i++) Check(numbers.Contains(i), "Missing checklist item " + i);
        Check(DecorLibrary.Find("neospace.decor.missing-future-asset") == null, "Unknown identifiers must not silently resolve to substitute assets.");
        Check(DecorLibrary.Find(null) == null && DecorLibrary.Find("") == null, "Empty identifiers must fail gracefully.");
        Check(Has("LAB glass", "neospace.decor.laboratory-beaker"), "Case-insensitive keyword search must find a laboratory beaker.");
        Check(Has("wrench", "neospace.decor.spanner"), "Synonym search must find a spanner.");
        Check(Has("lighting", "neospace.decor.desk-lamp"), "Category search must find lights.");
        Check(!Has("wrench unlikelyword", "neospace.decor.spanner"), "Every search term must match.");
        int all = 0;
        foreach (var entry in DecorLibrary.Search("  ")) all++;
        Check(all == entries.Count, "An empty query must show the complete library.");
        int wrongCategory = 0;
        foreach (var entry in DecorLibrary.Search("", "no such category")) wrongCategory++;
        Check(wrongCategory == 0, "Unknown categories must not return unrelated entries.");
        int failedQuery = 0;
        foreach (var entry in DecorLibrary.Search("xyzzynonexistent")) failedQuery++;
        Check(failedQuery == 0, "Unknown search must return no results.");

        var metreAsset = new DecorAssetDefinition { PrefabUnitsPerMetre = 1f };
        Check(Mathf.Abs(metreAsset.DefaultScale.x - NeospaceUnits.Mm(1000f)) < 0.0001f,
            "Metre-authored art must follow the configurator's calibrated unit scale.");
        var unavailable = new DecorAssetDefinition { Id = "test.unavailable", Ready = false, PrefabResourcePath = "unavailable" };
        bool callback = false;
        var load = DecorLibrary.LoadPrefabAsync(unavailable, prefab => { callback = true; Check(!prefab, "Unavailable assets must not fabricate a model."); });
        while (load.MoveNext()) { }
        Check(callback, "Unavailable loads must complete so loading feedback can clear.");
        failures = errors;
        return checks;
    }

    static bool Has(string query, string id)
    {
        foreach (var entry in DecorLibrary.Search(query)) if (entry.Id == id) return true;
        return false;
    }

    static bool Positive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);
}
