using System.Globalization;
using UnityEngine;

/// <summary>Stable space/decor identities, with geometric locators for legacy structure parts.</summary>
public static class DecorSurface
{
    public static bool WouldCycle(DecorInstance child, Transform surface)
    {
        if (surface == null) return false;
        DecorInstance ancestor = surface.GetComponentInParent<DecorInstance>();
        var visited = new System.Collections.Generic.HashSet<string>();
        while (ancestor != null)
        {
            if (ancestor == child || !visited.Add(ancestor.InstanceId)) return true;
            string parent = ancestor.Record.ParentInstanceId;
            ancestor = null;
            if (!string.IsNullOrEmpty(parent))
                foreach (DecorInstance candidate in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
                    if (!candidate.IsPreview && candidate.InstanceId == parent) { ancestor = candidate; break; }
        }
        return false;
    }

    /// <summary>Space's enclosing selection box is not a shelf or a tabletop.</summary>
    public static bool IsHelper(Collider collider)
    {
        SpaceInstance space = collider.GetComponent<SpaceInstance>();
        if (space != null) return true;
        return collider.GetComponentInParent<PanelSlotHandle>() != null &&
            collider.GetComponentInParent<PanelInstance>() == null;
    }

    /// <summary>Retain the cheap Space selection box, add exact passive surfaces for decor rays.</summary>
    public static void PrepareSpaceGeometry()
    {
        foreach (SpaceInstance instance in Object.FindObjectsByType<SpaceInstance>(FindObjectsSortMode.None))
            foreach (MeshFilter mesh in instance.GetComponentsInChildren<MeshFilter>())
            {
                if (mesh.sharedMesh == null || mesh.GetComponent<Renderer>() == null || mesh.GetComponent<Collider>() != null) continue;
                if (mesh.GetComponentInParent<DecorInstance>() != null) continue;
                MeshCollider collider = mesh.gameObject.AddComponent<MeshCollider>();
                collider.sharedMesh = mesh.sharedMesh;
            }
        Physics.SyncTransforms();
    }

    public static string Identity(Transform surface)
    {
        if (surface == null) return "";
        DecorInstance decor = surface.GetComponentInParent<DecorInstance>();
        if (decor != null) return "decor:" + decor.InstanceId;
        SpaceInstance space = surface.GetComponentInParent<SpaceInstance>();
        if (space != null) return "space:" + space.instanceId;
        PanelInstance panel = surface.GetComponentInParent<PanelInstance>();
        BeamConnections beam = surface.GetComponentInParent<BeamConnections>();
        Transform root = panel != null ? panel.transform : beam != null ? beam.transform.root : null;
        if (root == null) return "";
        Vector3 p = DecorScene.ToMetres(root.position) * 1000f;
        Vector3 e = root.rotation.eulerAngles;
        return (panel != null ? "panel" : "beam:" + StructureClipboard.CleanPartId(root.name)) + "|" +
            Mathf.RoundToInt(p.x).ToString(CultureInfo.InvariantCulture) + "," + Mathf.RoundToInt(p.y) + "," + Mathf.RoundToInt(p.z) + "|" +
            Mathf.RoundToInt(e.x * 10f) + "," + Mathf.RoundToInt(e.y * 10f) + "," + Mathf.RoundToInt(e.z * 10f);
    }

    /// <summary>
    /// Move a geometric locator ("beam:V3|x,y,z|rx,ry,rz" or "panel|x,y,z|…")
    /// by whole millimetres in X and Z, the way a module capture moves its
    /// beams to their own origin. Decor and Space identities pass through.
    /// </summary>
    public static string ShiftIdentity(string identity, int dxMm, int dzMm)
    {
        if (string.IsNullOrEmpty(identity) || (dxMm == 0 && dzMm == 0)) return identity;
        if (!identity.StartsWith("beam:", System.StringComparison.Ordinal) &&
            !identity.StartsWith("panel|", System.StringComparison.Ordinal)) return identity;
        string[] parts = identity.Split('|');
        if (parts.Length != 3) return identity;
        string[] xyz = parts[1].Split(',');
        if (xyz.Length != 3 ||
            !int.TryParse(xyz[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int x) ||
            !int.TryParse(xyz[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int z)) return identity;
        return parts[0] + "|" + (x + dxMm).ToString(CultureInfo.InvariantCulture) + "," + xyz[1] + "," +
            (z + dzMm).ToString(CultureInfo.InvariantCulture) + "|" + parts[2];
    }

    public static Transform Resolve(string parentId, string surfaceId, DecorInstance self)
    {
        if (!string.IsNullOrEmpty(parentId))
        {
            foreach (DecorInstance instance in Object.FindObjectsByType<DecorInstance>(FindObjectsSortMode.None))
                if (instance != self && !instance.IsPreview && instance.InstanceId == parentId) return instance.transform;
            foreach (SpaceInstance instance in Object.FindObjectsByType<SpaceInstance>(FindObjectsSortMode.None))
                if (instance.instanceId == parentId) return instance.transform;
        }
        if (string.IsNullOrEmpty(surfaceId)) return null;
        foreach (PanelInstance panel in Object.FindObjectsByType<PanelInstance>(FindObjectsSortMode.None))
            if (Identity(panel.transform) == surfaceId) return panel.transform;
        foreach (BeamConnections beam in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
            if (Identity(beam.transform) == surfaceId) return beam.transform.root;
        return null;
    }

    public static Transform AttachmentRoot(Collider collider)
    {
        DecorInstance decor = collider.GetComponentInParent<DecorInstance>();
        if (decor != null) return decor.transform;
        SpaceInstance space = collider.GetComponentInParent<SpaceInstance>();
        if (space != null) return space.transform;
        PanelInstance panel = collider.GetComponentInParent<PanelInstance>();
        if (panel != null) return panel.transform;
        BeamConnections beam = collider.GetComponentInParent<BeamConnections>();
        return beam != null ? beam.transform.root : null;
    }
}
