using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Finds the scene root a placed pose produced. Batch placement returns its
/// instances in placement order MINUS the parts it reused, split or refused,
/// so anything that must attach per-part data afterwards (part colours on
/// restore, undo, stamps) matches by identity and pose instead of by index.
/// </summary>
public static class PlacedPartLookup
{
    /// <summary>The candidate whose part id, position (within tolerance) and rotation (within 1°) match.</summary>
    public static Transform Find(IList<GameObject> candidates, string partId, Vector3 position,
        Quaternion rotation, float toleranceMm = 1f)
    {
        if (candidates == null || string.IsNullOrEmpty(partId))
            return null;

        float tol = NeospaceUnits.Mm(toleranceMm);
        float tolSq = tol * tol;
        Transform best = null;
        float bestSq = float.MaxValue;
        foreach (GameObject go in candidates)
        {
            if (go == null)
                continue;
            Transform t = go.transform;
            if (StructureClipboard.CleanPartId(t.name) != partId)
                continue;
            float sq = (t.position - position).sqrMagnitude;
            if (sq > tolSq || sq >= bestSq)
                continue;
            if (Quaternion.Angle(t.rotation, rotation) > 1f)
                continue;
            best = t;
            bestSq = sq;
        }
        return best;
    }

    /// <summary>Same match over every placed frame root in the scene (ghosts excluded).</summary>
    public static Transform FindInScene(string partId, Vector3 position, Quaternion rotation,
        int ghostLayerMask, float toleranceMm = 1f)
    {
        var roots = new List<GameObject>();
        var seen = new HashSet<Transform>();
        foreach (BeamConnections conn in Object.FindObjectsByType<BeamConnections>(FindObjectsSortMode.None))
        {
            if (conn == null)
                continue;
            Transform root = conn.transform.root;
            if ((ghostLayerMask & (1 << root.gameObject.layer)) != 0)
                continue;
            if (seen.Add(root))
                roots.Add(root.gameObject);
        }
        return Find(roots, partId, position, rotation, toleranceMm);
    }
}
