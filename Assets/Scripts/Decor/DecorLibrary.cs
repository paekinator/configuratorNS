using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Permanent asset-id resolution shared by browsing, placement and saved configurations.
/// Missing families stay in the catalogue; they never become substitute geometry.
/// </summary>
public static class DecorLibrary
{
    public const string CatalogueResourcePath = "Decor/decor-catalogue";
    public const int RequiredInventoryCount = 94;
    static readonly List<DecorAssetDefinition> _entries = new List<DecorAssetDefinition>();
    static readonly List<string> _categories = new List<string>();
    static readonly Dictionary<string, DecorAssetDefinition> _byId = new Dictionary<string, DecorAssetDefinition>(StringComparer.Ordinal);
    static readonly Dictionary<string, ResourceRequest> _pending = new Dictionary<string, ResourceRequest>(StringComparer.Ordinal);
    static readonly Dictionary<string, GameObject> _prefabs = new Dictionary<string, GameObject>(StringComparer.Ordinal);
    static bool _loaded;

    [Serializable]
    sealed class Catalogue
    {
        public int Version;
        public DecorAssetDefinition[] Entries;
    }

    public static IReadOnlyList<DecorAssetDefinition> Entries { get { EnsureLoaded(); return _entries; } }
    public static IReadOnlyList<string> Categories { get { EnsureLoaded(); return _categories; } }
    public static int AvailableCount
    {
        get
        {
            EnsureLoaded();
            int count = 0;
            foreach (var entry in _entries) if (entry.IsAvailable) count++;
            return count;
        }
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => Reload();

    public static void Reload()
    {
        _loaded = false;
        _entries.Clear();
        _categories.Clear();
        _byId.Clear();
        _pending.Clear();
        _prefabs.Clear();
    }

    static void EnsureLoaded()
    {
        if (_loaded) return;
        _loaded = true;
        var json = Resources.Load<TextAsset>(CatalogueResourcePath);
        if (!json)
        {
            Debug.LogError("[Decor] Required inventory catalogue is missing: Resources/" + CatalogueResourcePath);
            return;
        }
        try
        {
            var catalogue = JsonUtility.FromJson<Catalogue>(json.text);
            if (catalogue?.Entries != null)
                foreach (var entry in catalogue.Entries) Register(entry, false);
        }
        catch (Exception exception)
        {
            Debug.LogError("[Decor] Could not read the inventory catalogue: " + exception.Message);
        }

        // Sorted paths/name order makes accidental duplicate authoring deterministic.
        var definitions = Resources.LoadAll<DecorAssetOverride>("Decor/Definitions");
        Array.Sort(definitions, (left, right) => string.CompareOrdinal(left.name, right.name));
        var overrides = new HashSet<string>(StringComparer.Ordinal);
        foreach (var asset in definitions)
        {
            if (!asset || asset.Definition == null) continue;
            if (!overrides.Add(asset.Definition.Id ?? ""))
            {
                Debug.LogError("[Decor] Duplicate asset definition: " + asset.Definition.Id, asset);
                continue;
            }
            // Runtime failure flags and thumbnails must not mutate source ScriptableObjects.
            var entry = JsonUtility.FromJson<DecorAssetDefinition>(JsonUtility.ToJson(asset.Definition));
            entry.Variants = asset.Definition.Variants;
            entry.SetThumbnail(asset.Thumbnail);
            Register(entry, true);
        }
        _entries.Sort((left, right) =>
        {
            int compare = left.ChecklistNumber.CompareTo(right.ChecklistNumber);
            return compare != 0 ? compare : string.CompareOrdinal(left.Id, right.Id);
        });
        foreach (var entry in _entries)
            if (!_categories.Contains(entry.Category)) _categories.Add(entry.Category);
    }

    static void Register(DecorAssetDefinition entry, bool replace)
    {
        if (entry == null || string.IsNullOrWhiteSpace(entry.Id))
        {
            Debug.LogError("[Decor] Ignored an asset definition without a permanent id.");
            return;
        }
        if (_byId.TryGetValue(entry.Id, out var previous))
        {
            if (!replace) { Debug.LogError("[Decor] Duplicate catalogue id: " + entry.Id); return; }
            _entries.Remove(previous);
        }
        _byId[entry.Id] = entry;
        _entries.Add(entry);
    }

    public static DecorAssetDefinition Find(string assetId)
    {
        EnsureLoaded();
        return !string.IsNullOrEmpty(assetId) && _byId.TryGetValue(assetId, out var entry) ? entry : null;
    }

    public static IEnumerable<DecorAssetDefinition> Search(string query, string category = null)
    {
        EnsureLoaded();
        foreach (var entry in _entries)
            if ((string.IsNullOrEmpty(category) || string.Equals(category, entry.Category, StringComparison.OrdinalIgnoreCase)) && entry.Matches(query))
                yield return entry;
    }

    public static IEnumerator LoadPrefabAsync(string assetId, Action<GameObject> completed) =>
        LoadPrefabAsync(Find(assetId), completed);

    public static IEnumerator LoadPrefabAsync(DecorAssetDefinition entry, Action<GameObject> completed)
    {
        if (entry == null || !entry.IsAvailable) { completed?.Invoke(null); yield break; }
        string path = entry.PrefabResourcePath;
        if (_prefabs.TryGetValue(path, out var cached) && cached) { completed?.Invoke(cached); yield break; }
        if (!_pending.TryGetValue(path, out var request))
            _pending[path] = request = Resources.LoadAsync<GameObject>(path);
        yield return request;
        var prefab = request.asset as GameObject;
        _pending.Remove(path);
        if (prefab) _prefabs[path] = prefab;
        else entry.MarkLoadFailure();
        completed?.Invoke(prefab);
    }

    /// <summary>Restore path for the existing synchronous configuration loader.</summary>
    public static GameObject LoadPrefab(DecorAssetDefinition entry)
    {
        if (entry == null || !entry.IsAvailable) return null;
        if (_prefabs.TryGetValue(entry.PrefabResourcePath, out var cached) && cached) return cached;
        var prefab = Resources.Load<GameObject>(entry.PrefabResourcePath);
        if (prefab) _prefabs[entry.PrefabResourcePath] = prefab;
        else entry.MarkLoadFailure();
        return prefab;
    }

#if UNITY_EDITOR
    /// <summary>Transient in-memory fixtures for editor regression tests. Never included in a player.</summary>
    public static void RegisterTestAsset(DecorAssetDefinition entry, GameObject prefab)
    {
        EnsureLoaded();
        if (entry == null || !prefab || string.IsNullOrWhiteSpace(entry.PrefabResourcePath))
            throw new ArgumentException("A test asset needs a definition, prefab and resource cache key.");
        Register(entry, true);
        _prefabs[entry.PrefabResourcePath] = prefab;
        if (!_categories.Contains(entry.Category)) _categories.Add(entry.Category);
    }
#endif
}
