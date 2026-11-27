#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>Asset acceptance checks; missing inventory is explicit and never replaced by geometry.</summary>
public static class DecorLibraryValidation
{
    [Serializable]
    public sealed class Issue
    {
        public string AssetId;
        public string Severity;
        public string Message;
    }

    [Serializable]
    public sealed class Report
    {
        public int Required = DecorLibrary.RequiredInventoryCount;
        public int Catalogued;
        public int Available;
        public int Missing;
        public int Errors;
        public int Warnings;
        public List<Issue> Issues = new List<Issue>();
    }

    [MenuItem("NEOSPACE/Decor/Validate library")]
    public static void ValidateMenu()
    {
        var report = Validate();
        string folder = Path.GetFullPath("projects/configurator/validation/decor");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "asset-validation.json"), JsonUtility.ToJson(report, true));
        string message = $"[Decor] {report.Catalogued} catalogued, {report.Available} available, {report.Missing} assets required; " +
                         $"{report.Errors} errors, {report.Warnings} warnings. Report: {folder}/asset-validation.json";
        if (report.Errors > 0) Debug.LogError(message); else Debug.Log(message);
    }

    public static Report Validate()
    {
        DecorLibrary.Reload();
        var report = new Report { Catalogued = DecorLibrary.Entries.Count };
        var checklistNumbers = new HashSet<int>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in DecorLibrary.Entries)
        {
            if (!ids.Add(entry.Id)) Add(report, entry, "Error", "Duplicate stable asset id.");
            if (entry.ChecklistNumber > 0 && !checklistNumbers.Add(entry.ChecklistNumber))
                Add(report, entry, "Error", "Duplicate checklist number.");
            if (!entry.Id.StartsWith("neospace.decor.", StringComparison.Ordinal))
                Add(report, entry, "Error", "Expected a permanent neospace.decor.* identifier.");
            if (string.IsNullOrWhiteSpace(entry.Name) || string.IsNullOrWhiteSpace(entry.Category))
                Add(report, entry, "Error", "Name and category are required.");
            if (!Positive(entry.SizeMm.x) || !Positive(entry.SizeMm.y) || !Positive(entry.SizeMm.z))
                Add(report, entry, "Error", "Every physical dimension must be finite and positive in millimetres.");
            if (!Positive(entry.PrefabUnitsPerMetre)) Add(report, entry, "Error", "PrefabUnitsPerMetre must be positive.");
            if (entry.Placement == 0 || ((int)entry.Placement & ~7) != 0)
                Add(report, entry, "Error", "Placement must permit floor, wall and/or surface.");
            if (!entry.IsAvailable)
            {
                report.Missing++;
                Add(report, entry, "Missing", entry.AvailabilityMessage);
                // Permit review before marking an imported production asset Ready.
                if (!string.IsNullOrWhiteSpace(entry.PrefabResourcePath)) ValidateProductionAsset(report, entry);
                continue;
            }
            report.Available++;
            ValidateProductionAsset(report, entry);
        }
        for (int number = 1; number <= DecorLibrary.RequiredInventoryCount; number++)
            if (!checklistNumbers.Contains(number)) Add(report, null, "Error", "Checklist item " + number + " is absent.");

        var definitionIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var registration in Resources.LoadAll<DecorAssetOverride>("Decor/Definitions"))
            if (registration && registration.Definition != null && !definitionIds.Add(registration.Definition.Id ?? ""))
                Add(report, registration.Definition, "Error", "Multiple production definitions override this asset id.");
        return report;
    }

    static void ValidateProductionAsset(Report report, DecorAssetDefinition entry)
    {
        var prefab = Resources.Load<GameObject>(entry.PrefabResourcePath);
        if (!prefab) { Add(report, entry, "Error", "Ready asset has no prefab at its Resources path."); return; }
        if (prefab.transform.localScale != Vector3.one)
            Add(report, entry, "Error", "Prefab root scale must be 1,1,1. Bake importer scale into a visual child.");
        if (prefab.transform.localRotation != Quaternion.identity || prefab.transform.localPosition != Vector3.zero)
            Add(report, entry, "Warning", "Prefab root position/rotation should be zero.");
        if (string.IsNullOrWhiteSpace(entry.Source) || string.IsNullOrWhiteSpace(entry.License))
            Add(report, entry, "Error", "Source and redistribution licence must be recorded before an asset is ready.");
        if (!entry.Thumbnail) Add(report, entry, "Error", "A recognisable production thumbnail is required.");
        else if (entry.Thumbnail.texture && Mathf.Max(entry.Thumbnail.texture.width, entry.Thumbnail.texture.height) > 1024)
            Add(report, entry, "Warning", "Thumbnail is larger than 1024px; use a 256-512px sprite.");

        var renderers = prefab.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) Add(report, entry, "Error", "Prefab has no renderers.");
        var colliders = prefab.GetComponentsInChildren<Collider>(true);
        bool selectable = false;
        foreach (var collider in colliders) if (collider.enabled && !collider.isTrigger) selectable = true;
        if (!selectable) Add(report, entry, "Error", "A simple, enabled non-trigger collider is required for selection and surface support.");
        foreach (var body in prefab.GetComponentsInChildren<Rigidbody>(true))
            if (!body.isKinematic) Add(report, entry, "Error", "Decor must be static/kinematic, not fall under physics while editing.");

        long triangles = 0;
        foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            if (filter.sharedMesh) triangles += TriangleCount(filter.sharedMesh);
        foreach (var renderer in prefab.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            if (renderer.sharedMesh) triangles += TriangleCount(renderer.sharedMesh);
        if (triangles > 60000 && !prefab.GetComponentInChildren<LODGroup>(true))
            Add(report, entry, "Warning", "Over 60,000 triangles with no LODGroup. Profile dense furnished scenes on target devices.");
        if (renderers.Length > 12)
            Add(report, entry, "Warning", "More than 12 renderers. Consider shared materials, atlases and batching.");

        var checkedMaterials = new HashSet<Material>();
        foreach (var renderer in renderers)
        foreach (var material in renderer.sharedMaterials)
        {
            if (!material) { Add(report, entry, "Error", "A renderer has an unassigned material."); continue; }
            if (!checkedMaterials.Add(material)) continue;
            ValidateMaterial(report, entry, material);
        }
        ValidateBounds(report, entry, prefab, renderers);
        ValidateVariants(report, entry, prefab, checkedMaterials);
    }

    static void ValidateMaterial(Report report, DecorAssetDefinition entry, Material material)
    {
        if (!material.shader || !material.shader.isSupported)
        {
            Add(report, entry, "Error", "Unsupported or missing shader on " + material.name + ".");
            return;
        }
        string shaderName = material.shader.name;
        string pipelineTag = material.GetTag("RenderPipeline", false, "");
        if (!shaderName.StartsWith("Universal Render Pipeline/", StringComparison.Ordinal) && pipelineTag != "UniversalPipeline")
            Add(report, entry, "Error", material.name + " is not authored for the active Universal Render Pipeline.");
        foreach (string property in material.GetTexturePropertyNames())
        {
            var texture = material.GetTexture(property);
            if (!texture) continue;
            if (Mathf.Max(texture.width, texture.height) > 2048)
                Add(report, entry, "Warning", material.name + " has a texture over 2048px; review platform import overrides.");
            string path = AssetDatabase.GetAssetPath(texture);
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            if (importer && importer.isReadable)
                Add(report, entry, "Warning", texture.name + " keeps an unnecessary CPU copy (Read/Write enabled).");
            if (importer && !importer.mipmapEnabled)
                Add(report, entry, "Warning", texture.name + " has no mipmaps for distance rendering.");
        }
    }

    static void ValidateVariants(Report report, DecorAssetDefinition entry, GameObject prefab, HashSet<Material> checkedMaterials)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (entry.Variants == null) return;
        foreach (var variant in entry.Variants)
        {
            if (variant == null || string.IsNullOrWhiteSpace(variant.Id) || !ids.Add(variant.Id))
            {
                Add(report, entry, "Error", "Variants require unique, non-empty permanent ids.");
                continue;
            }
            if (!string.IsNullOrEmpty(variant.ModelRoot) && !prefab.transform.Find(variant.ModelRoot))
                Add(report, entry, "Error", "Variant " + variant.Id + " references a missing model child.");
            if (variant.RendererMaterials == null) continue;
            foreach (var assignment in variant.RendererMaterials)
            {
                if (assignment == null) { Add(report, entry, "Error", "Null variant material assignment."); continue; }
                var target = string.IsNullOrEmpty(assignment.RendererPath) ? prefab.transform : prefab.transform.Find(assignment.RendererPath);
                var renderer = target ? target.GetComponent<Renderer>() : null;
                if (!renderer || assignment.MaterialSlot < 0 || assignment.MaterialSlot >= renderer.sharedMaterials.Length)
                    Add(report, entry, "Error", "Variant " + variant.Id + " references a missing renderer or material slot.");
                if (!assignment.Material) Add(report, entry, "Error", "Variant " + variant.Id + " has no material.");
                else if (checkedMaterials.Add(assignment.Material)) ValidateMaterial(report, entry, assignment.Material);
            }
        }
    }

    static void ValidateBounds(Report report, DecorAssetDefinition entry, GameObject prefab, Renderer[] renderers)
    {
        var bounds = new Bounds();
        bool first = true;
        foreach (var renderer in renderers)
        {
            // Dimensions describe the default model; alternate forms may have
            // different bounds (for example a folded and a hanging garment).
            bool active = true;
            for (Transform t = renderer.transform; t != null && t != prefab.transform; t = t.parent)
                if (!t.gameObject.activeSelf) { active = false; break; }
            if (!active) continue;
            if (renderer is ParticleSystemRenderer || renderer is TrailRenderer || renderer is LineRenderer) continue;
            var local = renderer.localBounds;
            var matrix = prefab.transform.worldToLocalMatrix * renderer.transform.localToWorldMatrix;
            for (int x = -1; x <= 1; x += 2)
            for (int y = -1; y <= 1; y += 2)
            for (int z = -1; z <= 1; z += 2)
            {
                Vector3 corner = matrix.MultiplyPoint3x4(local.center + Vector3.Scale(local.extents, new Vector3(x, y, z)));
                if (first) { bounds = new Bounds(corner, Vector3.zero); first = false; }
                else bounds.Encapsulate(corner);
            }
        }
        if (first) return;
        Vector3 millimetres = bounds.size * (1000f / Mathf.Max(0.0001f, entry.PrefabUnitsPerMetre));
        for (int axis = 0; axis < 3; axis++)
            if (Mathf.Abs(millimetres[axis] - entry.SizeMm[axis]) > Mathf.Max(5f, entry.SizeMm[axis] * 0.15f))
            {
                Add(report, entry, "Warning", "Measured prefab dimensions " + millimetres.ToString("F0") +
                    " mm differ from metadata " + entry.SizeMm.ToString("F0") + " mm. Verify physical scale and orientation.");
                break;
            }
    }

    static long TriangleCount(Mesh mesh)
    {
        long count = 0;
        for (int i = 0; i < mesh.subMeshCount; i++)
            if (mesh.GetTopology(i) == MeshTopology.Triangles) count += (long)mesh.GetIndexCount(i) / 3;
        return count;
    }

    static bool Positive(float value) => value > 0f && !float.IsNaN(value) && !float.IsInfinity(value);

    static void Add(Report report, DecorAssetDefinition entry, string severity, string message)
    {
        report.Issues.Add(new Issue { AssetId = entry?.Id ?? "catalogue", Severity = severity, Message = message });
        if (severity == "Error") report.Errors++;
        else if (severity == "Warning") report.Warnings++;
    }
}
#endif
