using System;
using System.Collections.Generic;

/// <summary>
/// Durable decor state. Positions are physical metres (including local attachment
/// positions), rotations are quaternions and scales are dimensionless. World pose
/// is always retained as a fallback when a parent/surface cannot be resolved.
/// Asset ids are catalogue keys, never Unity instance ids or prefab filenames.
/// </summary>
[Serializable]
public sealed class DecorRecord
{
    public string InstanceId;
    public string AssetId;
    public float X, Y, Z;
    public float RotationX, RotationY, RotationZ, RotationW = 1f;
    public float ScaleX = 1f, ScaleY = 1f, ScaleZ = 1f;
    public string VariantId;
    public string MaterialId;
    public bool HasTint;
    public float TintR = 1f, TintG = 1f, TintB = 1f, TintA = 1f;
    public string ParentInstanceId;
    public string SurfaceId;
    public float SurfaceNormalX, SurfaceNormalY = 1f, SurfaceNormalZ;
    public float LocalX, LocalY, LocalZ;
    public float LocalRotationX, LocalRotationY, LocalRotationZ, LocalRotationW = 1f;
    public float LocalScaleX = 1f, LocalScaleY = 1f, LocalScaleZ = 1f;

    public DecorRecord Clone() => (DecorRecord)MemberwiseClone();

    public static List<DecorRecord> Copy(IEnumerable<DecorRecord> records)
    {
        var copy = new List<DecorRecord>();
        if (records != null)
            foreach (DecorRecord record in records)
                if (record != null) copy.Add(record.Clone());
        return copy;
    }
}
