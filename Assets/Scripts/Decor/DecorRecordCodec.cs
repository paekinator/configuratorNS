using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

/// <summary>Versioned binary decor block shared by the existing NS1/NSS1 saves.</summary>
public static class DecorRecordCodec
{
    public const int MaxInstances = 10000;
    const int MaxStringBytes = 4096;
    static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

    public static byte[] Encode(IEnumerable<DecorRecord> records)
    {
        List<DecorRecord> sorted = DecorRecord.Copy(records);
        if (sorted.Count > MaxInstances) throw new ArgumentException("Too many decor instances.");
        sorted.Sort((a, b) => StringComparer.Ordinal.Compare(a.InstanceId, b.InstanceId));
        ValidateRelationships(sorted);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Utf8, true);
        writer.Write((byte)1);
        writer.Write(sorted.Count);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (DecorRecord record in sorted)
        {
            Validate(record, ids);
            WriteString(writer, record.InstanceId); WriteString(writer, record.AssetId);
            writer.Write(record.X); writer.Write(record.Y); writer.Write(record.Z);
            writer.Write(record.RotationX); writer.Write(record.RotationY); writer.Write(record.RotationZ); writer.Write(record.RotationW);
            writer.Write(record.ScaleX); writer.Write(record.ScaleY); writer.Write(record.ScaleZ);
            WriteString(writer, record.VariantId); WriteString(writer, record.MaterialId);
            writer.Write(record.HasTint);
            writer.Write(record.TintR); writer.Write(record.TintG); writer.Write(record.TintB); writer.Write(record.TintA);
            WriteString(writer, record.ParentInstanceId); WriteString(writer, record.SurfaceId);
            writer.Write(record.SurfaceNormalX); writer.Write(record.SurfaceNormalY); writer.Write(record.SurfaceNormalZ);
            writer.Write(record.LocalX); writer.Write(record.LocalY); writer.Write(record.LocalZ);
            writer.Write(record.LocalRotationX); writer.Write(record.LocalRotationY); writer.Write(record.LocalRotationZ); writer.Write(record.LocalRotationW);
            writer.Write(record.LocalScaleX); writer.Write(record.LocalScaleY); writer.Write(record.LocalScaleZ);
        }
        return stream.ToArray();
    }

    public static List<DecorRecord> Decode(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(stream, Utf8, true);
            if (reader.ReadByte() != 1) throw new InvalidDataException("This decor data requires a newer configurator.");
            int count = reader.ReadInt32();
            if (count < 0 || count > MaxInstances) throw new InvalidDataException("Implausible decor count.");
            var result = new List<DecorRecord>(count);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                var record = new DecorRecord
                {
                    InstanceId = ReadString(reader), AssetId = ReadString(reader),
                    X = reader.ReadSingle(), Y = reader.ReadSingle(), Z = reader.ReadSingle(),
                    RotationX = reader.ReadSingle(), RotationY = reader.ReadSingle(), RotationZ = reader.ReadSingle(), RotationW = reader.ReadSingle(),
                    ScaleX = reader.ReadSingle(), ScaleY = reader.ReadSingle(), ScaleZ = reader.ReadSingle(),
                    VariantId = ReadString(reader), MaterialId = ReadString(reader), HasTint = reader.ReadBoolean(),
                    TintR = reader.ReadSingle(), TintG = reader.ReadSingle(), TintB = reader.ReadSingle(), TintA = reader.ReadSingle(),
                    ParentInstanceId = ReadString(reader), SurfaceId = ReadString(reader),
                    SurfaceNormalX = reader.ReadSingle(), SurfaceNormalY = reader.ReadSingle(), SurfaceNormalZ = reader.ReadSingle(),
                    LocalX = reader.ReadSingle(), LocalY = reader.ReadSingle(), LocalZ = reader.ReadSingle(),
                    LocalRotationX = reader.ReadSingle(), LocalRotationY = reader.ReadSingle(), LocalRotationZ = reader.ReadSingle(), LocalRotationW = reader.ReadSingle(),
                    LocalScaleX = reader.ReadSingle(), LocalScaleY = reader.ReadSingle(), LocalScaleZ = reader.ReadSingle()
                };
                Validate(record, ids);
                result.Add(record);
            }
            if (stream.Position != stream.Length) throw new InvalidDataException("Unexpected trailing decor data.");
            ValidateRelationships(result);
            return result;
        }
        catch (Exception error) when (error is IOException || error is ArgumentException || error is DecoderFallbackException)
        {
            throw new ConfigurationCodeException(ConfigurationCodeException.Kind.Corrupt, "The saved decor data is invalid: " + error.Message, error);
        }
    }

    public static string Signature(IEnumerable<DecorRecord> records) => Convert.ToBase64String(Encode(records));

    static void ValidateRelationships(List<DecorRecord> records)
    {
        var parents = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (DecorRecord record in records)
            if (!string.IsNullOrWhiteSpace(record.InstanceId)) parents[record.InstanceId] = record.ParentInstanceId;
        var complete = new HashSet<string>(StringComparer.Ordinal);
        foreach (string start in parents.Keys)
        {
            var path = new HashSet<string>(StringComparer.Ordinal);
            string current = start;
            while (!string.IsNullOrEmpty(current) && !complete.Contains(current) && parents.TryGetValue(current, out string parent))
            {
                if (!path.Add(current)) throw new ArgumentException("Decor attachments contain a cycle.");
                current = parent;
            }
            complete.UnionWith(path);
        }
    }

    static void Validate(DecorRecord r, HashSet<string> ids)
    {
        if (string.IsNullOrWhiteSpace(r.InstanceId) || string.IsNullOrWhiteSpace(r.AssetId))
            throw new ArgumentException("Decor needs both an instance id and an asset id.");
        if (!ids.Add(r.InstanceId)) throw new ArgumentException("Duplicate decor instance id: " + r.InstanceId);
        foreach (float value in new[] { r.X, r.Y, r.Z, r.RotationX, r.RotationY, r.RotationZ, r.RotationW,
            r.ScaleX, r.ScaleY, r.ScaleZ, r.TintR, r.TintG, r.TintB, r.TintA, r.SurfaceNormalX, r.SurfaceNormalY, r.SurfaceNormalZ, r.LocalX, r.LocalY, r.LocalZ,
            r.LocalRotationX, r.LocalRotationY, r.LocalRotationZ, r.LocalRotationW, r.LocalScaleX, r.LocalScaleY, r.LocalScaleZ })
            if (float.IsNaN(value) || float.IsInfinity(value)) throw new ArgumentException("Decor transforms must be finite.");
        if (r.ScaleX <= 0f || r.ScaleY <= 0f || r.ScaleZ <= 0f || r.LocalScaleX <= 0f || r.LocalScaleY <= 0f || r.LocalScaleZ <= 0f)
            throw new ArgumentException("Decor scale must be positive.");
        if (r.RotationX*r.RotationX + r.RotationY*r.RotationY + r.RotationZ*r.RotationZ + r.RotationW*r.RotationW < 0.000001f ||
            r.LocalRotationX*r.LocalRotationX + r.LocalRotationY*r.LocalRotationY + r.LocalRotationZ*r.LocalRotationZ + r.LocalRotationW*r.LocalRotationW < 0.000001f)
            throw new ArgumentException("Decor rotation must be a nonzero quaternion.");
    }

    static void WriteString(BinaryWriter writer, string value)
    {
        byte[] bytes = Utf8.GetBytes(value ?? string.Empty);
        if (bytes.Length > MaxStringBytes) throw new ArgumentException("Decor identifier is too long.");
        writer.Write(bytes.Length); writer.Write(bytes);
    }

    static string ReadString(BinaryReader reader)
    {
        int length = reader.ReadInt32();
        if (length < 0 || length > MaxStringBytes || length > reader.BaseStream.Length - reader.BaseStream.Position)
            throw new InvalidDataException("Invalid decor identifier length.");
        return Utf8.GetString(reader.ReadBytes(length));
    }
}
