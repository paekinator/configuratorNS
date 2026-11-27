using System.Collections.Generic;
using UnityEngine;

/// <summary>Pure record tests for furnished editable-block stamping.</summary>
public static class DecorClipboardSelfTest
{
    public static int RunAll(out List<string> failures)
    {
        var errors = new List<string>();
        int checks = 0;
        void Check(bool value, string message) { checks++; if (!value) errors.Add(message); }
        var parent = new DecorRecord
        {
            InstanceId = "source-parent", AssetId = "vendor.missing-but-preserved",
            X = 1.2f, Y = .9f, Z = .5f,
            SurfaceId = "beam:V3|1000,0,500|0,0,0",
            LocalX = .2f, LocalY = .9f,
            VariantId = "oak", MaterialId = "wood", HasTint = true, TintR = .4f,
            ScaleX = 1.2f, ScaleY = 1.2f, ScaleZ = 1.2f
        };
        var child = new DecorRecord
        {
            InstanceId = "source-child", AssetId = "neospace.decor.book",
            X = 1.224f, Y = 1.02f, Z = .5f,
            ParentInstanceId = parent.InstanceId, SurfaceId = "decor:" + parent.InstanceId,
            LocalX = .02f, LocalY = .1f
        };
        var source = new List<DecorRecord> { child, parent };
        Vector3 anchor = DecorScene.FromMetres(1, 0, .5f);
        Vector3 target = DecorScene.FromMetres(2, 0, 3);
        Quaternion turn = Quaternion.Euler(0, 90, 0);
        var moved = StructureClipboard.TransformDecorForStamp(source, anchor, target, turn);
        Check(moved.Count == 2, "Every furnished record is copied, including missing art.");
        Check(moved[0].InstanceId != child.InstanceId && moved[1].InstanceId != parent.InstanceId,
            "A stamp gives every decor root a new instance id.");
        Check(moved[0].InstanceId != moved[1].InstanceId, "Nested decor instances have distinct ids.");
        Check(moved[0].ParentInstanceId == moved[1].InstanceId && moved[0].SurfaceId == "decor:" + moved[1].InstanceId,
            "Child-before-parent order still remaps nested attachment identities.");
        Check(Mathf.Abs(moved[1].X - 2) < .0001f && Mathf.Abs(moved[1].Y - .9f) < .0001f && Mathf.Abs(moved[1].Z - 2.8f) < .0001f,
            "Decor follows the exact structural pivot and quarter-turn in physical metres.");
        Check(Quaternion.Angle(turn, new Quaternion(moved[1].RotationX, moved[1].RotationY, moved[1].RotationZ, moved[1].RotationW)) < .01f,
            "A stamped object's orientation turns with its structure.");
        Check(moved[1].SurfaceId == "beam:V3|2000,0,3000|0,900,0",
            "Geometric structural support locators use the translated/rotated support pose.");
        Check(moved[0].LocalX == child.LocalX && moved[0].LocalY == child.LocalY,
            "Nested attachment local coordinates remain unchanged.");
        Check(moved[1].AssetId == parent.AssetId && moved[1].VariantId == "oak" && moved[1].MaterialId == "wood" &&
              moved[1].ScaleX == 1.2f && moved[1].HasTint && moved[1].TintR == .4f,
            "Missing identifiers, materials, variants, colour and scale survive a furnished stamp.");
        Check(parent.InstanceId == "source-parent" && parent.X == 1.2f && child.ParentInstanceId == parent.InstanceId,
            "Stamping never mutates the saved model or reusable clipboard buffer.");
        var again = StructureClipboard.TransformDecorForStamp(source, anchor, target, turn);
        Check(again[0].InstanceId != moved[0].InstanceId && again[1].InstanceId != moved[1].InstanceId,
            "Repeated stamps never reuse previous instance identities.");

        var free = new DecorRecord
        {
            InstanceId = "free", AssetId = "future.asset", X = 1,
            SurfaceNormalX = 1, SurfaceNormalY = 0, SurfaceNormalZ = 0
        };
        var freeMoved = StructureClipboard.TransformDecorForStamp(new[] { free }, Vector3.zero, Vector3.zero, turn)[0];
        Check(Mathf.Abs(freeMoved.SurfaceNormalZ + 1) < .001f && Mathf.Abs(freeMoved.SurfaceNormalX) < .001f,
            "Free support normals rotate into the stamped world's coordinates.");
        free.ParentInstanceId = "external-room-piece";
        free.SurfaceId = "space:external-room-piece";
        var detached = StructureClipboard.TransformDecorForStamp(new[] { free }, Vector3.zero, Vector3.zero, turn)[0];
        Check(string.IsNullOrEmpty(detached.ParentInstanceId) && string.IsNullOrEmpty(detached.SurfaceId),
            "A copied item cannot remain attached to an external original room piece.");
        Check(Mathf.Abs(detached.X) < .001f && Mathf.Abs(detached.Z + 1) < .001f,
            "Unknown/external support falls back to the transported editable world pose.");
        Check(StructureClipboard.TransformDecorForStamp(null, Vector3.zero, Vector3.zero, Quaternion.identity).Count == 0,
            "Older configurations with no decor yield an empty furnished stamp.");

        // A module capture moves its decor's beam/panel locators with the structure.
        Check(DecorSurface.ShiftIdentity("beam:V3|1000,0,500|0,0,0", -880, -440) == "beam:V3|120,0,60|0,0,0",
            "A beam locator moves by whole millimetres in X and Z.");
        Check(DecorSurface.ShiftIdentity("panel|10,20,30|0,900,0", 88, -30) == "panel|98,20,0|0,900,0",
            "A panel locator moves the same way; height and rotation stay.");
        Check(DecorSurface.ShiftIdentity("decor:x", -880, -440) == "decor:x" &&
              DecorSurface.ShiftIdentity("space:y", -880, -440) == "space:y",
            "Decor and Space identities pass through a shift unchanged.");
        string unshifted = "beam:V3|1000,0,500|0,0,0";
        Check(ReferenceEquals(DecorSurface.ShiftIdentity(unshifted, 0, 0), unshifted) &&
              DecorSurface.ShiftIdentity(null, 88, 88) == null && DecorSurface.ShiftIdentity("", 88, 88) == "",
            "A zero shift returns the same string, and empty identities stay empty.");
        failures = errors;
        return checks;
    }
}
