using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Provider-neutral design intent. Dimensions are physical millimetres.
/// Object x/z are footprint centres relative to the room centre; local +z is the back.
/// Only this bounded data contract is accepted from a model, never code or prefab paths.</summary>
[Serializable]
public sealed class DesignSpec
{
    public int schemaVersion = 1;
    public string title;
    public string summary;
    public string[] assumptions = Array.Empty<string>();
    public int roomWidthMm = 5000;
    public int roomDepthMm = 5000;
    public float cameraYawDegrees = -35f;
    public float cameraPitchDegrees = 25f;
    public DesignObject[] objects = Array.Empty<DesignObject>();
    public DesignDecor[] decor = Array.Empty<DesignDecor>();
}

[Serializable]
public sealed class DesignObject
{
    public string id;
    public string kind;
    public int xMm, zMm;
    public float yawDegrees;
    public int widthMm, depthMm, heightMm;
    public int levels = 1;
    public int bays = 1;
    public int headboardHeightMm;
    public string panelColor = "#FFFFF4";
    public string frameColor = "#C8CCD0";
    public string accentColor = "#ABC4B2";
    public bool backPanel;
    public bool sidePanels;
}

[Serializable]
public sealed class DesignDecor
{
    public string assetId;
    public string variantId;
    public string surfaceObjectId;
    public float xMm, yMm, zMm, yawDegrees;
    public float scaleX = 1, scaleY = 1, scaleZ = 1;
    public string colorHex;
}

[Serializable]
public sealed class DesignBuildReport
{
    public bool success;
    public string message;
    public string configurationCode;
    public DesignSpec normalizedSpec;
    public List<string> warnings = new List<string>();
    public List<DesignObjectDimensions> actualObjects = new List<DesignObjectDimensions>();
    public int beamCount, panelCount, decorCount;
}

[Serializable]
public sealed class DesignObjectDimensions
{
    public string id, kind;
    public int widthMm, depthMm, heightMm;
    public int xMm, zMm;
    public float yawDegrees;
}

/// <summary>Pure catalogue resolution, also used before touching a live build.</summary>
public static class DesignSpecNormalizer
{
    public sealed class ResolvedObject
    {
        public DesignObject spec;
        public int widthSize, depthSize, postSize, rearPostSize, depthBays;
        public int widthSpanMm, depthSpanMm;
        public int[] rows;
        public int WidthSpan => widthSpanMm * spec.bays;
        public int DepthSpan => depthSpanMm * depthBays;
    }

    public static bool TryNormalize(DesignSpec input, out DesignSpec normalized,
        out List<ResolvedObject> resolved, List<string> warnings, out string error)
    {
        normalized = null;
        resolved = new List<ResolvedObject>();
        error = null;
        if (input == null || input.schemaVersion != 1)
        { error = "The design response has an unsupported schema."; return false; }
        if (input.objects == null || input.objects.Length == 0)
        { error = "No structures were proposed. Describe the furniture to generate."; return false; }
        if (input.objects.Length > 24 || (input.decor != null && input.decor.Length > 80))
        { error = "This design exceeds the limit of 24 structures and 80 accessories."; return false; }
        if (input.roomWidthMm < 1000 || input.roomDepthMm < 1000 || input.roomWidthMm > 30000 || input.roomDepthMm > 30000)
        { error = "Room width and depth must be between 1,000 and 30,000 mm."; return false; }
        normalized = JsonUtility.FromJson<DesignSpec>(JsonUtility.ToJson(input));
        normalized.decor ??= Array.Empty<DesignDecor>();
        normalized.assumptions ??= Array.Empty<string>();
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (DesignObject o in normalized.objects)
        {
            if (o == null) { error = "The design includes an empty object."; return false; }
            o.kind = (o.kind ?? "").Trim().ToLowerInvariant();
            if (o.kind == "nightstand") o.kind = "bedside";
            if (o.kind == "partition") o.kind = "divider";
            if (o.kind == "shelving" || o.kind == "bookshelf") o.kind = "shelf";
            if (o.kind != "bed" && o.kind != "bedside" && o.kind != "shelf" && o.kind != "wardrobe" &&
                o.kind != "desk" && o.kind != "bench" && o.kind != "divider")
            { error = "Unsupported structure type: " + o.kind + ". Use bed, bedside, shelf, wardrobe, desk, bench or divider."; return false; }
            if (string.IsNullOrWhiteSpace(o.id) || !ids.Add(o.id))
            { error = "Every structure needs a unique, non-empty id."; return false; }
            if (o.widthMm < 200 || o.widthMm > 6000 || o.depthMm < 150 || o.depthMm > 4500 || o.heightMm < 200 || o.heightMm > 2500 ||
                Mathf.Abs((long)o.xMm) > 30000 || Mathf.Abs((long)o.zMm) > 30000 || !Finite(o.yawDegrees))
            { error = o.id + ": requested dimensions or position are outside the supported range."; return false; }
            o.bays = Mathf.Clamp(o.bays, 1, 5);
            if (o.kind == "bed") o.bays = Mathf.Max(2, o.bays);
            // Hardware limit: no distance between posts longer than this kind may
            // carry. Bays are added rather than trusting the model to remember.
            float maxSpan = Mathf.Max(176f, HardwareLimits.MaxSpanMm(o.kind));
            int askedBays = o.bays;
            // Judge the catalogue span the request would snap to, not the raw
            // request: 1100 mm snaps to a 1056 mm span and needs no extra bay.
            while (o.bays < 5 && Skeleton.HSkeletonLength(NearestH((o.widthMm - 41f) / o.bays)) > maxSpan + .5f) o.bays++;
            int depthBays = Mathf.Max(o.kind == "bed" ? 2 : 1, Mathf.CeilToInt((o.depthMm - 41f) / Mathf.Min(maxSpan, 1408f) - .001f));
            int widthSize = SpanSize((o.widthMm - 41f) / o.bays, maxSpan);
            int depthSize = SpanSize((o.depthMm - 41f) / depthBays, maxSpan);
            if (o.bays != askedBays)
                warnings.Add(o.id + ": " + o.bays + " bays, so no distance between posts exceeds " + Mathf.RoundToInt(maxSpan) + " mm.");
            int postSize = NearestV(o.heightMm);
            int rearSize = o.kind == "bed" && o.headboardHeightMm > o.heightMm ? NearestV(o.headboardHeightMm) : postSize;
            int widthSpan = Mathf.RoundToInt(Skeleton.HSkeletonLength(widthSize));
            int depthSpan = Mathf.RoundToInt(Skeleton.HSkeletonLength(depthSize));
            int oldW = o.widthMm, oldD = o.depthMm, oldH = o.heightMm;
            o.widthMm = widthSpan * o.bays + 41;
            o.depthMm = depthSpan * depthBays + 41;
            o.heightMm = Mathf.RoundToInt(Skeleton.VBodyLength(postSize) + 10);
            o.headboardHeightMm = rearSize > postSize ? Mathf.RoundToInt(Skeleton.VBodyLength(rearSize) + 10) : 0;
            o.yawDegrees = Mathf.Repeat(Mathf.Round(o.yawDegrees / 90f) * 90f, 360f);
            o.xMm = Mathf.RoundToInt(o.xMm / 88f) * 88;
            o.zMm = Mathf.RoundToInt(o.zMm / 88f) * 88;
            if (o.kind != "bed" && o.heightMm > HardwareLimits.Get("maxFreestandingHeightToDepth", 4f) * o.depthMm)
                warnings.Add(o.id + ": tall for its depth. Stand it against a wall and fix it to the wall.");
            if (oldW != o.widthMm || oldD != o.depthMm || oldH != o.heightMm)
                warnings.Add(o.id + ": catalogue dimensions " + o.widthMm + " × " + o.depthMm + " × " + o.heightMm + " mm (W × D × H)." );
            int maxRow = postSize - 1;
            int count = (o.kind == "bed" || o.kind == "desk" || o.kind == "bench") ? 1 : Mathf.Clamp(o.levels, 1, Mathf.Min(6, maxRow / 2 + 1));
            o.levels = count;
            var rows = new int[count];
            for (int i = 0; i < count; i++) rows[i] = count == 1 ? maxRow : Mathf.RoundToInt(Mathf.Lerp(0, maxRow, i / (float)(count - 1)));
            resolved.Add(new ResolvedObject { spec = o, widthSize = widthSize, depthSize = depthSize, postSize = postSize,
                rearPostSize = rearSize, depthBays = depthBays, widthSpanMm = widthSpan, depthSpanMm = depthSpan, rows = rows });
        }
        for (int i = 0; i < normalized.objects.Length; i++)
        {
            DesignObject a = normalized.objects[i];
            Vector2 half = HalfFootprint(a);
            if (Mathf.Abs(a.xMm) + half.x > normalized.roomWidthMm * .5f || Mathf.Abs(a.zMm) + half.y > normalized.roomDepthMm * .5f)
            { error = a.id + " extends outside the room after catalogue sizing. Move it inward or enlarge the room."; return false; }
            for (int j = 0; j < i; j++)
            {
                DesignObject b = normalized.objects[j]; Vector2 other = HalfFootprint(b);
                if (Mathf.Abs(a.xMm - b.xMm) < half.x + other.x + 10 && Mathf.Abs(a.zMm - b.zMm) < half.y + other.y + 10)
                { error = a.id + " overlaps " + b.id + " after catalogue sizing. Increase their separation."; return false; }
            }
        }
        foreach (DesignDecor d in normalized.decor)
        {
            if (d == null || string.IsNullOrEmpty(d.assetId) || !Finite(d.xMm) || !Finite(d.yMm) || !Finite(d.zMm) || !Finite(d.yawDegrees) ||
                !Finite(d.scaleX) || !Finite(d.scaleY) || !Finite(d.scaleZ) || Mathf.Abs(d.xMm) > 30000 || Mathf.Abs(d.zMm) > 30000 || d.yMm < 0 || d.yMm > 5000)
            { error = "An accessory has an invalid asset or transform."; return false; }
            d.scaleX = Mathf.Clamp(d.scaleX == 0 ? 1 : d.scaleX, .25f, 3f);
            d.scaleY = Mathf.Clamp(d.scaleY == 0 ? 1 : d.scaleY, .25f, 3f);
            d.scaleZ = Mathf.Clamp(d.scaleZ == 0 ? 1 : d.scaleZ, .25f, 3f);
        }
        return true;
    }

    static bool Finite(float f) => !float.IsNaN(f) && !float.IsInfinity(f);
    static int NearestH(float mm)
    {
        int best = 1; float delta = float.PositiveInfinity;
        foreach (int size in CatalogueData.HSizes)
        { float d = Mathf.Abs(Skeleton.HSkeletonLength(size) - mm); if (d < delta) { best = size; delta = d; } }
        return best;
    }
    /// <summary>The catalogue span closest to the request that does not exceed the hardware limit.</summary>
    static int SpanSize(float mm, float maxSpanMm)
    {
        int best = 0; float delta = float.PositiveInfinity;
        foreach (int size in CatalogueData.HSizes)
        {
            float span = Skeleton.HSkeletonLength(size);
            if (best != 0 && span > maxSpanMm + .5f) continue;
            float d = Mathf.Abs(span - mm); if (d < delta) { best = size; delta = d; }
        }
        return best != 0 ? best : NearestH(mm);
    }
    static int NearestV(float mm)
    {
        int best = 3; float delta = float.PositiveInfinity;
        foreach (int size in CatalogueData.VSizes)
        { if (size < 3) continue; float d = Mathf.Abs(Skeleton.VBodyLength(size) + 10 - mm); if (d < delta) { best = size; delta = d; } }
        return best;
    }
    public static Vector2 HalfFootprint(DesignObject o) => Mathf.RoundToInt(o.yawDegrees / 90) % 2 == 0
        ? new Vector2(o.widthMm, o.depthMm) * .5f : new Vector2(o.depthMm, o.widthMm) * .5f;
}
