using System;
using UnityEngine;

/// <summary>A physical insertion point for compatible contents, such as stems inside a vase.</summary>
public sealed class DecorPlacementSocket : MonoBehaviour
{
    public string[] AcceptedAssetIds = Array.Empty<string>();
    public Vector3 LocalPosition;

    public static bool TryFind(Collider support, string assetId, out Vector3 position)
    {
        position = default;
        var owner = support ? support.GetComponentInParent<DecorInstance>() : null;
        if (!owner || !owner.Visual) return false;
        foreach (var socket in owner.Visual.GetComponentsInChildren<DecorPlacementSocket>())
        {
            if (socket.AcceptedAssetIds == null) continue;
            foreach (string accepted in socket.AcceptedAssetIds)
                if (string.Equals(accepted, assetId, StringComparison.Ordinal))
                { position = socket.transform.TransformPoint(socket.LocalPosition); return true; }
        }
        return false;
    }
}
