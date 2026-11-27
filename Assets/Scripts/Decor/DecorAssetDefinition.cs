using System;
using UnityEngine;

/// <summary>The supporting surfaces this family can be placed on.</summary>
[Flags]
public enum DecorPlacement
{
    Floor = 1,
    Wall = 2,
    Surface = 4
}

/// <summary>
/// Stable, lightweight catalogue metadata. The catalogue contains no model references,
/// so browsing does not load 94 models and their textures into memory.
/// </summary>
[Serializable]
public sealed class DecorAssetDefinition
{
    public int ChecklistNumber;
    public string Id;
    public string Name;
    public string Category;
    public string Description;
    public string[] Keywords = Array.Empty<string>();
    public Vector3 SizeMm;
    [Tooltip("Show the selected model's width and length in the placement/editing panel.")]
    public bool ShowDimensions;
    public DecorPlacement Placement = DecorPlacement.Surface;
    public bool AllowResize;
    public bool SupportsColor;
    public string PrefabResourcePath;
    public string ThumbnailResourcePath;
    public bool Ready;
    public string MissingReason;
    public string Source;
    public string License;
    public string Attribution;
    public float PrefabUnitsPerMetre = 1f;
    [Tooltip("Optional transform path for the default geometry, alongside variant model roots.")]
    public string DefaultModelRoot;
    public string DefaultVariantName;
    public DecorMaterialVariant[] Variants = Array.Empty<DecorMaterialVariant>();

    [NonSerialized] Sprite _thumbnail;
    [NonSerialized] bool _thumbnailRead;
    [NonSerialized] string _loadFailure;

    public bool IsAvailable => Ready && !string.IsNullOrWhiteSpace(PrefabResourcePath) && string.IsNullOrEmpty(_loadFailure);
    public string AvailabilityMessage => IsAvailable ? "Ready to place" :
        !string.IsNullOrEmpty(_loadFailure) ? _loadFailure :
        !string.IsNullOrEmpty(MissingReason) ? MissingReason : "Asset required";

    /// <summary>Apply to the visual child; instance transforms retain a logical scale of one.</summary>
    public Vector3 DefaultScale => Vector3.one * (NeospaceUnits.Mm(1000f) / Mathf.Max(0.0001f, PrefabUnitsPerMetre));

    public Sprite Thumbnail
    {
        get
        {
            if (!_thumbnailRead)
            {
                _thumbnailRead = true;
                if (!string.IsNullOrEmpty(ThumbnailResourcePath))
                    _thumbnail = Resources.Load<Sprite>(ThumbnailResourcePath);
            }
            return _thumbnail;
        }
    }

    public bool Matches(string query)
    {
        if (string.IsNullOrWhiteSpace(query)) return true;
        // Each word must match, in any searchable field. "lab glass" finds beakers.
        foreach (string word in query.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
        {
            if (Contains(Name, word) || Contains(Category, word) || Contains(Description, word)) continue;
            bool found = false;
            if (Keywords != null)
                foreach (string keyword in Keywords)
                    if (Contains(keyword, word)) { found = true; break; }
            if (!found) return false;
        }
        return true;
    }

    static bool Contains(string value, string query) =>
        !string.IsNullOrEmpty(value) && value.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;

    public DecorMaterialVariant FindVariant(string id)
    {
        if (Variants == null || string.IsNullOrEmpty(id)) return null;
        foreach (var variant in Variants)
            if (variant != null && string.Equals(variant.Id, id, StringComparison.Ordinal)) return variant;
        return null;
    }

    /// <summary>Local model dimensions, independent of the instance's rotation.</summary>
    public Vector3 GetSizeMm(string variantId)
    {
        var variant = FindVariant(variantId);
        return variant != null && variant.SizeMm.x > 0f && variant.SizeMm.y > 0f && variant.SizeMm.z > 0f
            ? variant.SizeMm : SizeMm;
    }

    /// <summary>Uses shared materials, leaving the source prefab and other instances unchanged.</summary>
    public bool ApplyVariant(GameObject visual, string id)
    {
        if (!visual) return false;
        var variant = FindVariant(id);
        // Geometry choices use passive children of the same prefab. All choices
        // have stable IDs, and the saved record retains unknown future choices.
        if (!string.IsNullOrEmpty(DefaultModelRoot))
        {
            Transform selected = variant != null && !string.IsNullOrEmpty(variant.ModelRoot)
                ? visual.transform.Find(variant.ModelRoot) : null;
            Transform standard = visual.transform.Find(DefaultModelRoot);
            if (standard) standard.gameObject.SetActive(selected == null || selected == standard);
            if (Variants != null)
                foreach (var choice in Variants)
                {
                    if (choice == null || string.IsNullOrEmpty(choice.ModelRoot)) continue;
                    Transform model = visual.transform.Find(choice.ModelRoot);
                    if (model) model.gameObject.SetActive(model == selected);
                }
        }
        if (variant == null) return false;
        if (variant.RendererMaterials == null) return true;
        foreach (var assignment in variant.RendererMaterials)
        {
            if (assignment == null || !assignment.Material) continue;
            Transform target = string.IsNullOrEmpty(assignment.RendererPath) ? visual.transform : visual.transform.Find(assignment.RendererPath);
            var renderer = target ? target.GetComponent<Renderer>() : null;
            if (!renderer) continue;
            var materials = renderer.sharedMaterials;
            if (assignment.MaterialSlot < 0 || assignment.MaterialSlot >= materials.Length) continue;
            materials[assignment.MaterialSlot] = assignment.Material;
            renderer.sharedMaterials = materials;
        }
        return true;
    }

    internal void SetThumbnail(Sprite thumbnail)
    {
        _thumbnail = thumbnail;
        _thumbnailRead = thumbnail != null;
    }

    internal void MarkLoadFailure() => _loadFailure = "Model unavailable. Saved items will be preserved.";
}

[Serializable]
public sealed class DecorMaterialVariant
{
    public string Id;
    public string Name;
    [Tooltip("Measured model dimensions in millimetres. Zero retains the family's default dimensions.")]
    public Vector3 SizeMm;
    [Tooltip("Optional geometry child path relative to the visual prefab root.")]
    public string ModelRoot;
    public DecorRendererMaterial[] RendererMaterials = Array.Empty<DecorRendererMaterial>();
}

[Serializable]
public sealed class DecorRendererMaterial
{
    [Tooltip("Transform path relative to the visual prefab root. Empty means the root renderer.")]
    public string RendererPath;
    public int MaterialSlot;
    public Material Material;
}
