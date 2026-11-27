using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Portable save/history regressions; included in the existing configuration self-test.</summary>
public static class DecorPersistenceSelfTest
{
    public static int RunAll(out List<string> failures)
    {
        var errors = new List<string>(); failures = errors;
        int checks = 0;
        void Check(bool pass, string name) { checks++; if (!pass) errors.Add("Decor: " + name); }
        bool Rejects(Action action) { try { action(); return false; } catch (Exception e) { return e is ArgumentException || e is ConfigurationCodeException; } }

        var first = new DecorRecord
        {
            InstanceId = "furniture-01", AssetId = "unavailable-vendor/armchair",
            X = 13.123456f, Y = .35f, Z = -4.98765f,
            RotationY = .38268343f, RotationW = .9238795f,
            ScaleX = 1.2f, ScaleY = .85f, ScaleZ = 1.1f,
            VariantId = "oak-light", MaterialId = "linen/natural", HasTint = true,
            TintR = .125f, TintG = .25f, TintB = .5f, TintA = .75f,
            ParentInstanceId = "space-piece-01", SurfaceId = "panel|1,2,3|up",
            SurfaceNormalX = .7071068f, SurfaceNormalY = .7071068f,
            LocalX = .12345f, LocalY = .6789f, LocalZ = -.22f,
            LocalRotationX = .5f, LocalRotationW = .8660254f,
            LocalScaleX = .5f, LocalScaleY = .75f, LocalScaleZ = 1.25f
        };
        var second = new DecorRecord { InstanceId = "furniture-02", AssetId = "catalogue/table", ParentInstanceId = first.InstanceId };
        var model = ConfigurationCodec.Decode(ConfigurationCodeSelfTest.GoldenCode);
        model.Decor.Add(first); model.Decor.Add(second);
        string code = ConfigurationCodec.Encode(model);
        ConfigurationModel restored = ConfigurationCodec.Decode(code);
        Check(restored.Beams.Count == 1 && restored.Decor.Count == 2, "structure and decor share one saved configuration");
        Check(DecorRecordCodec.Signature(restored.Decor) == DecorRecordCodec.Signature(model.Decor), "every transform, identity, material and attachment field survives exactly");
        Check(ConfigurationCodec.Encode(restored) == code, "saved furnished code is deterministic after reopen");
        Check(restored.Decor[0].AssetId == first.AssetId, "unknown library ids remain intact without catalogue availability");
        restored.Decor.Reverse();
        Check(ConfigurationCodec.Encode(restored) == code, "decor creation order does not change saved code");
        Check(ConfigurationCodec.Decode(ConfigurationCodeSelfTest.GoldenCode).Decor.Count == 0, "legacy configurations load with no decor");
        restored.Decor[0].X += .004f;
        Check(ConfigurationCodec.Encode(restored) != code, "sub-centimetre edits change the persisted state");
        restored.Decor.RemoveAt(0);
        Check(ConfigurationCodec.Decode(ConfigurationCodec.Encode(restored)).Decor.Count == 1, "deletion persists on subsequent save");
        List<DecorRecord> clone = DecorRecord.Copy(model.Decor); clone[0].X = 999f;
        Check(model.Decor[0].X == first.X, "history copies do not share mutable records");
        Check(Rejects(() => DecorRecordCodec.Encode(new[] { first, first.Clone() })), "duplicate instance identities are rejected");
        DecorRecord cycleA = first.Clone(); DecorRecord cycleB = second.Clone();
        cycleA.ParentInstanceId = cycleB.InstanceId;
        Check(Rejects(() => DecorRecordCodec.Encode(new[] { cycleA, cycleB })), "cyclic decor attachments are rejected");
        DecorRecord bad = first.Clone(); bad.X = float.NaN;
        Check(Rejects(() => DecorRecordCodec.Encode(new[] { bad })), "nonfinite transforms are rejected");
        bad = first.Clone(); bad.ScaleY = 0f;
        Check(Rejects(() => DecorRecordCodec.Encode(new[] { bad })), "zero scales are rejected");
        byte[] packed = DecorRecordCodec.Encode(model.Decor);
        Array.Resize(ref packed, packed.Length - 1);
        Check(Rejects(() => DecorRecordCodec.Decode(packed)), "truncated decor cannot overrun its extension");

        var space = new SpaceHistory.SceneState();
        space.Add(new SpaceHistory.InstanceState
        {
            InstanceId = "space-piece-01", PieceId = "sample", PieceName = "Sample",
            Code = ConfigurationCodeSelfTest.GoldenCode, Position = new Vector3(15.84f, 0f, -7.92f), YawDegrees = 90f
        });
        space.Decor.AddRange(DecorRecord.Copy(model.Decor));
        string spaceCode = SpaceCodec.Encode(space);
        List<SpaceHistory.InstanceState> reopenedSpace = SpaceCodec.Decode(spaceCode);
        Check(reopenedSpace[0].InstanceId == space[0].InstanceId, "space attachment parent ids survive sharing");
        Check(Vector3.Distance(reopenedSpace[0].Position, space[0].Position) < .0001f, "furnished spaces preserve absolute structural origin");
        Check(DecorRecordCodec.Signature(SpaceHistory.DecorOf(reopenedSpace)) == DecorRecordCodec.Signature(space.Decor), "space sharing carries all decor fields");
        Check(SpaceCodec.Encode(reopenedSpace) == spaceCode, "furnished space re-encodes identically");
        SpaceHistory.SceneState historyCopy = SpaceHistory.CopyState(space); historyCopy.Decor[0].VariantId = "changed";
        Check(space.Decor[0].VariantId == first.VariantId, "space undo snapshots deeply copy decor variants");
        // Editing a placed design: its own furnishings (parented to the piece)
        // are re-issued from the new code, while free room decor stays.
        var room = first.Clone(); room.InstanceId = "room-decor-01"; room.ParentInstanceId = null; room.SurfaceId = null;
        space.Decor.Add(room);
        var edited = SpaceEditSession.ApplyEdit(space, new HashSet<int> { 0 }, space[0].Code,
            space[0].Code, 100f, "Updated", false);
        var editedScene = (SpaceHistory.SceneState)edited;
        Check(editedScene.RegenerateDecorFor.Contains("space-piece-01"), "editing a block re-issues that block's decor from its new code");
        Check(SpaceHistory.DecorOf(edited).Count == 1 && SpaceHistory.DecorOf(edited)[0].InstanceId == "room-decor-01",
            "editing a block retains independent room decor and drops the block's own");
        space.Decor.Remove(room);
        var decorOnly = new SpaceHistory.SceneState(); decorOnly.Decor.Add(first.Clone());
        Check(SpaceHistory.DecorOf(SpaceCodec.Decode(SpaceCodec.Encode(decorOnly))).Count == 1, "decor-only spaces can save and reopen");
        var removed = new SpaceHistory.SceneState(space);
        var removedBack = (SpaceHistory.SceneState)SpaceCodec.Decode(SpaceCodec.Encode(removed));
        Check(removedBack.DecorIncluded && removedBack.Decor.Count == 0, "an explicitly cleared furnishing set does not regenerate embedded decor");
        return checks;
    }
}
