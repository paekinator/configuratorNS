using System.Collections.Generic;
using System.IO;

/// <summary>
/// Headless checks for individual part colours and colour groups: the
/// swatch code table, the group table's semantics, and the configuration
/// code's colour extension (round trip, determinism, legacy byte layout,
/// corrupt input). Scene behaviour is covered by PartColorRuntimeRegression.
/// </summary>
public static class PartColorSelfTest
{
    public static int RunAll(out List<string> failures)
    {
        var list = new List<string>();
        failures = list;
        int total = 0;
        void Check(bool ok, string label)
        {
            total++;
            if (!ok)
                list.Add("PartColor: " + label);
        }

        // ------------------------------------------------------------
        // Swatch codes are permanent, unique and round-trip
        // ------------------------------------------------------------
        var codes = new HashSet<int>();
        foreach (FinishStyle.Swatch s in FinishStyle.Swatches)
        {
            Check(s.Code > 0 && s.Code <= 255 && codes.Add(s.Code), $"swatch {s.Id} has a unique code in 1..255");
            Check(FinishStyle.CodeOf(s.Id) == s.Code && FinishStyle.IdOf(s.Code) == s.Id,
                $"swatch {s.Id} round-trips id <-> code");
            FinishStyle.TryFindByCode(s.Code, out FinishStyle.Swatch found);
            Check(found.Label == s.Label, $"swatch {s.Id} is found by code");
        }
        Check(FinishStyle.CodeOf("nope") == 0 && FinishStyle.IdOf(0) == null && FinishStyle.IdOf(250) == null,
            "unknown swatch ids and codes resolve to nothing");
        Check(FinishStyle.LabelOf(0) == "Palette", "code 0 reads as the palette");

        int rgb = FinishStyle.CustomColorCode(" #12abef ");
        int black = FinishStyle.CustomColorCode("000000");
        int white = FinishStyle.CustomColorCode("#FFFFFF");
        Check(rgb == 0x0112ABEF && FinishStyle.IdOf(rgb) == "#12ABEF" && FinishStyle.CodeOf("#12abef") == rgb,
            "custom RGB has a deterministic self-contained identity and canonical hex id");
        Check(black != 0 && PartColor.Of(black).IsDefault == false && white == 0x01FFFFFF,
            "black and white are explicit colours, not the default sentinel");
        Check(!FinishStyle.TryCustomColorCode("#FFF", out _) && !FinishStyle.TryCustomColorCode("#12345678", out _) &&
              !FinishStyle.TryCustomColorCode("#XX0000", out _) && !FinishStyle.TryCustomColorCode(null, out _),
            "malformed, shorthand and alpha hex inputs are rejected");
        Check(!FinishStyle.IsCustomColorCode(256) && !FinishStyle.IsCustomColorCode(-1) &&
              !FinishStyle.IsCustomColorCode(0x02000000), "custom RGB accepts only its reserved integer range");
        Check(FinishStyle.TryFindByCode(rgb, out FinishStyle.Swatch custom) &&
              UnityEngine.Mathf.Abs(custom.Color.r - 18f / 255f) < 0.00001f &&
              UnityEngine.Mathf.Abs(custom.Color.g - 171f / 255f) < 0.00001f &&
              UnityEngine.Mathf.Abs(custom.Color.b - 239f / 255f) < 0.00001f && custom.Color.a == 1f,
            "RGB identities resolve exact opaque colour channels");

        // ------------------------------------------------------------
        // Group table semantics (isolated from whatever the scene holds)
        // ------------------------------------------------------------
        List<ColorGroupRecord> saved = PartColorGroups.Snapshot();
        try
        {
            PartColorGroups.Clear();
            int first = PartColorGroups.Create(4);
            Check(first == 1 && PartColorGroups.SwatchOf(1) == 4, "the first group gets id 1");
            int second = PartColorGroups.Create(3);
            Check(second == 2, "the second group gets the next free id");
            PartColorGroups.Remove(1);
            Check(PartColorGroups.Create(6) == 1, "freed ids are reused lowest-first");
            Check(PartColorGroups.Resolve(PartColor.InGroup(2)) == 3, "a grouped part resolves to its group's swatch");
            Check(PartColorGroups.Resolve(PartColor.Of(5)) == 5, "an explicit swatch resolves to itself");
            Check(PartColorGroups.Resolve(new PartColor { Group = 99, Swatch = 7 }) == 7,
                "a missing group falls back to the part's own swatch");
            Check(PartColorGroups.Resolve(default) == 0, "the default colour resolves to the palette");

            PartColorGroups.Merge(new[]
            {
                new ColorGroupRecord { Group = 2, Swatch = 8 },
                new ColorGroupRecord { Group = 5, Swatch = 8 }
            });
            Check(PartColorGroups.SwatchOf(2) == 3 && PartColorGroups.SwatchOf(5) == 8,
                "merge keeps existing groups and adds the missing ones");

            Check(PartColorGroups.NameOf(2) == "Group 2", "an unnamed group is called Group N");
            Check(PartColorGroups.Rename(2, "  Doors ") && PartColorGroups.NameOf(2) == "Doors",
                "renaming trims and keeps the name");
            Check(!PartColorGroups.Rename(2, "Doors"), "renaming to the same name is a no-op");
            Check(!PartColorGroups.Rename(99, "Nope"), "a missing group cannot be named");
            List<ColorGroupRecord> withName = PartColorGroups.Snapshot();
            Check(withName.Find(g => g.Group == 2).Name == "Doors", "the snapshot carries the name");
            PartColorGroups.Rename(2, "");
            Check(PartColorGroups.NameOf(2) == "Group 2", "an empty name goes back to Group N");
            PartColorGroups.Restore(withName);
            Check(PartColorGroups.NameOf(2) == "Doors", "restore brings the name back");
            PartColorGroups.Remove(2);
            PartColorGroups.Merge(withName);
            Check(PartColorGroups.NameOf(2) == "Doors", "merge brings a new group's name with it");

            int versionBefore = PartColorGroups.Version;
            PartColorGroups.Restore(PartColorGroups.Snapshot());
            Check(PartColorGroups.Version == versionBefore, "restoring an identical table is a no-op");
            PartColorGroups.Restore(new[] { new ColorGroupRecord { Group = 7, Swatch = 1 } });
            Check(PartColorGroups.Count == 1 && PartColorGroups.SwatchOf(7) == 1, "restore replaces the table");
            PartColorGroups.Set(7, rgb);
            List<ColorGroupRecord> rgbSnapshot = PartColorGroups.Snapshot();
            PartColorGroups.Clear();
            PartColorGroups.Restore(rgbSnapshot);
            Check(PartColorGroups.Resolve(PartColor.InGroup(7)) == rgb,
                "custom RGB survives group snapshots and resolves through grouped parts");
        }
        finally
        {
            PartColorGroups.Restore(saved);
        }

        // ------------------------------------------------------------
        // Dressing keys order and compare by (face, slot, kind)
        // ------------------------------------------------------------
        DressingKey k1 = DressingKey.Make(0, -132f, DressingKind.Veneer);
        DressingKey k2 = DressingKey.Make(0, 44.4f, DressingKind.CapSide);
        Check(k1.CompareTo(k2) < 0 && k2.SlotMm == 44 && !k1.Equals(k2), "keys compare by face then slot, slots round to whole mm");
        Check(DressingKey.WholeFrame.IsWholeFrame && DressingKey.WholeFrame.CompareTo(k1) > 0,
            "the whole-frame key sorts after every face");

        // ------------------------------------------------------------
        // Codec: everything the extension stores survives a round trip
        // ------------------------------------------------------------
        ConfigurationModel rich = BuildColoredModel();
        string code = ConfigurationCodec.Encode(rich);
        ConfigurationModel back = ConfigurationCodec.Decode(code);

        Check(back.HasColorData, "the decoded model carries colour data");
        Check(back.BasePanelSwatch == 2 && back.BaseDressingSwatch == 6, "the palette pair survives");
        Check(back.ColorGroups.Count == 2 &&
              back.ColorGroups[0].Group == 1 && back.ColorGroups[0].Swatch == 4 &&
              back.ColorGroups[1].Group == 3 && back.ColorGroups[1].Swatch == 8,
            "groups survive in canonical order");

        PanelRecord grouped = back.Panels.Find(p => p.XMm == 100);
        Check(grouped.Color.Equals(PartColor.InGroup(1)), "a grouped panel colour survives");
        PanelRecord explicitPanel = back.Panels.Find(p => p.XMm == 200);
        Check(explicitPanel.Color.Equals(PartColor.Of(3)), "an explicit panel swatch survives");
        PanelRecord plainPanel = back.Panels.Find(p => p.XMm == 300);
        Check(plainPanel.Color.IsDefault, "an uncoloured panel stays on the palette");

        BeamRecord beam = back.Beams.Find(b => b.XMm == 88);
        Check(beam.Dressing != null && beam.Dressing.Count == 3, "three dressing entries survive on the coloured beam");
        if (beam.Dressing != null && beam.Dressing.Count == 3)
        {
            Check(beam.Dressing[0].Key.Face == 0 && beam.Dressing[0].Key.SlotMm == -132 &&
                  beam.Dressing[0].Key.Kind == (byte)DressingKind.Veneer &&
                  beam.Dressing[0].Color.Equals(PartColor.InGroup(3)),
                "a veneer entry survives with its negative slot and group");
            Check(beam.Dressing[1].Key.Face == 2 && beam.Dressing[1].Key.Kind == (byte)DressingKind.CapSide &&
                  beam.Dressing[1].Color.Equals(PartColor.Of(5)),
                "a cap entry survives with its explicit swatch");
            Check(beam.Dressing[2].Key.IsWholeFrame && beam.Dressing[2].Color.Equals(PartColor.Of(7)),
                "the whole-frame entry survives and sorts last");
        }
        BeamRecord plainBeam = back.Beams.Find(b => b.XMm == 0);
        Check(plainBeam.Dressing == null || plainBeam.Dressing.Count == 0, "an uncoloured beam has no entries");

        // ------------------------------------------------------------
        // Group names ride in their own block (0x11): a reader without it
        // keeps the colours and drops only the labels.
        // ------------------------------------------------------------
        ConfigurationModel named = BuildColoredModel();
        int firstGroup = named.ColorGroups[0].Group;
        ColorGroupRecord namedRecord = named.ColorGroups[0];
        namedRecord.Name = "Doors";
        named.ColorGroups[0] = namedRecord;
        string namedCode = ConfigurationCodec.Encode(named);
        ConfigurationModel namedBack = ConfigurationCodec.Decode(namedCode);
        Check(namedCode != code, "naming a group changes the code");
        Check(namedBack.ColorGroups.Find(g => g.Group == firstGroup).Name == "Doors", "a group name survives a round trip");
        Check(string.IsNullOrEmpty(namedBack.ColorGroups.Find(g => g.Group != firstGroup).Name), "an unnamed group stays unnamed");
        Check(namedBack.ColorGroups.Find(g => g.Group != firstGroup).DisplayName.StartsWith("Group "),
            "an unnamed group displays as Group N");
        Check(ConfigurationCodec.Encode(namedBack) == namedCode, "encode(decode(code)) == code with a named group");
        ConfigurationModel blankName = BuildColoredModel();
        ColorGroupRecord blankRecord = blankName.ColorGroups[0];
        blankRecord.Name = "   ";
        blankName.ColorGroups[0] = blankRecord;
        Check(ConfigurationCodec.Encode(blankName) == code, "a blank name writes no names block");
        Check(ConfigurationCodec.Encode(back) == code, "encode(decode(code)) == code with colours");

        // ------------------------------------------------------------
        // A palette-only design encodes exactly as before colours existed
        // ------------------------------------------------------------
        ConfigurationModel plain = BuildPlainModel();
        Check(!plain.HasColorData, "a plain model has no colour data");
        string plainCode = ConfigurationCodec.Encode(plain);
        ConfigurationModel defaults = BuildPlainModel();
        BeamRecord withDefaults = defaults.Beams[0];
        withDefaults.Dressing = new List<DressingColorEntry>
        {
            new DressingColorEntry { Key = DressingKey.Make(1, 44f, DressingKind.Veneer), Color = PartColor.Default }
        };
        defaults.Beams[0] = withDefaults;
        Check(ConfigurationCodec.Encode(defaults) == plainCode, "default-coloured entries do not change the code");
        var golden = new ConfigurationModel();
        golden.Beams.Add(new BeamRecord { PartCode = 1, XMm = 0, YMm = 305, ZMm = 0, OrientIndex = 0 });
        Check(ConfigurationCodec.Encode(golden) == ConfigurationCodeSelfTest.GoldenCode,
            "custom colour support leaves the frozen v1 golden code unchanged");
        Check(!ConfigurationCodec.Decode(plainCode).HasColorData, "a plain code decodes without colour data");
        Check(ConfigurationCodec.Encode(StripColors(rich)) == plainCode,
            "stripping the colours yields the plain code (same geometry)");

        // ------------------------------------------------------------
        // Determinism: entry, group and record order never matter
        // ------------------------------------------------------------
        ConfigurationModel shuffled = BuildColoredModel();
        shuffled.Beams.Reverse();
        shuffled.Panels.Reverse();
        shuffled.ColorGroups.Reverse();
        foreach (BeamRecord b in shuffled.Beams)
            b.Dressing?.Reverse();
        Check(ConfigurationCodec.Encode(shuffled) == code, "entry, group and record order do not change the code");

        // RGB uses a separate additive block; every existing colour location
        // and mixed catalogue/RGB value must survive without changing geometry.
        ConfigurationModel customModel = BuildColoredModel();
        customModel.BasePanelSwatch = black;
        customModel.BaseDressingSwatch = white;
        customModel.ColorGroups[0] = new ColorGroupRecord { Group = 1, Swatch = rgb, Name = "Custom doors" };
        PanelRecord customPanel = customModel.Panels[1];
        customPanel.Color = new PartColor { Group = 99, Swatch = rgb };
        customModel.Panels[1] = customPanel;
        BeamRecord customBeam = customModel.Beams[1];
        customBeam.Dressing[0] = new DressingColorEntry { Key = DressingKey.WholeFrame, Color = PartColor.Of(black) };
        customModel.Beams[1] = customBeam;
        string customCode = ConfigurationCodec.Encode(customModel);
        ConfigurationModel customBack = ConfigurationCodec.Decode(customCode);
        Check(customBack.BasePanelSwatch == black && customBack.BaseDressingSwatch == white,
            "both custom RGB palette slots survive a design code");
        Check(customBack.ColorGroups.Find(g => g.Group == 1).Swatch == rgb &&
              customBack.ColorGroups.Find(g => g.Group == 1).Name == "Custom doors" &&
              customBack.ColorGroups.Find(g => g.Group == 3).Swatch == 8,
            "custom and catalogue groups keep their exact identities and names together");
        Check(customBack.Panels.Find(p => p.XMm == 200).Color.Equals(new PartColor { Group = 99, Swatch = rgb }) &&
              customBack.Panels.Find(p => p.XMm == 100).Color.Equals(PartColor.InGroup(1)),
            "panel custom RGB fallback and group membership survive together");
        List<DressingColorEntry> customDressing = customBack.Beams.Find(b => b.XMm == 88).Dressing;
        Check(customDressing != null && customDressing.Count == 3 &&
              customDressing.Find(e => e.Key.IsWholeFrame).Color.Equals(PartColor.Of(black)) &&
              customDressing.Find(e => e.Key.Face == 2).Color.Equals(PartColor.Of(5)),
            "custom and catalogue dressing colours survive without duplicate entries");
        Check(ConfigurationCodec.Encode(customBack) == customCode, "custom RGB code round trip is byte-stable");
        customModel.Beams.Reverse(); customModel.Panels.Reverse(); customModel.ColorGroups.Reverse();
        foreach (BeamRecord b in customModel.Beams) b.Dressing?.Reverse();
        Check(ConfigurationCodec.Encode(customModel) == customCode, "custom RGB encoding is canonical after record reordering");

        // ------------------------------------------------------------
        // Hand-assembled payloads: unknown extensions skip, bad indices fail
        // ------------------------------------------------------------
        string unknownExt = Wrap(RawBody(new byte[] { 0x7F, 0x02, 0xAA, 0xBB }));
        bool unknownOk = false;
        try
        {
            ConfigurationModel m = ConfigurationCodec.Decode(unknownExt);
            unknownOk = m.Beams.Count == 1 && m.Panels.Count == 1 && !m.HasColorData;
        }
        catch (ConfigurationCodeException) { }
        Check(unknownOk, "an unknown extension type is skipped");

        // Colour block: version 1, palette 0/0, no groups, ONE panel colour
        // pointing at panel index 5 of a one-panel code.
        byte[] badPanel = { 0x10, 0x09, 0x01, 0x00, 0x00, 0x00, 0x01, 0x05, 0x00, 0x01, 0x00 };
        Check(FailsCorrupt(Wrap(RawBody(badPanel))), "a panel colour past the panel count is rejected as corrupt");

        // Same block with a valid index: decodes to that colour.
        byte[] goodPanel = { 0x10, 0x09, 0x01, 0x00, 0x00, 0x00, 0x01, 0x00, 0x00, 0x03, 0x00 };
        bool goodOk = false;
        try
        {
            ConfigurationModel m = ConfigurationCodec.Decode(Wrap(RawBody(goodPanel)));
            goodOk = m.Panels.Count == 1 && m.Panels[0].Color.Equals(PartColor.Of(3));
        }
        catch (ConfigurationCodeException) { }
        Check(goodOk, "a hand-assembled colour block decodes");

        // A dressing entry on beam index 9 of a one-beam code.
        byte[] badBeam = { 0x10, 0x0C, 0x01, 0x00, 0x00, 0x00, 0x00, 0x01, 0x09, 0x00, 0x00, 0x01, 0x00, 0x02 };
        Check(FailsCorrupt(Wrap(RawBody(badBeam))), "a veneer colour past the beam count is rejected as corrupt");

        // A newer colour block version is skipped rather than refused.
        byte[] newer = { 0x10, 0x03, 0x02, 0xFF, 0xFF };
        bool newerOk = false;
        try
        {
            ConfigurationModel m = ConfigurationCodec.Decode(Wrap(RawBody(newer)));
            newerOk = !m.HasColorData && m.Beams.Count == 1;
        }
        catch (ConfigurationCodeException) { }
        Check(newerOk, "a newer colour block version is skipped");

        // Hand-authored RGB block: black = varuint 0x01000000. Follow it
        // with a legacy palette to ensure extension order cannot erase RGB.
        byte[] customBlock = { 0x12, 0x09, 0x01, 0x80, 0x80, 0x80, 0x08, 0, 0, 0, 0 };
        byte[] legacyPalette = { 0x10, 0x06, 0x01, 0x03, 0x04, 0, 0, 0 };
        var combined = new List<byte>(customBlock); combined.AddRange(legacyPalette);
        ConfigurationModel ordered = ConfigurationCodec.Decode(Wrap(RawBody(combined.ToArray(), 2)));
        Check(ordered.BasePanelSwatch == black && ordered.BaseDressingSwatch == 0,
            "RGB overrides legacy colours regardless of extension order");
        combined[0] = 0x7F; // simulate a reader that does not recognise 0x12
        ConfigurationModel oldReader = ConfigurationCodec.Decode(Wrap(RawBody(combined.ToArray(), 2)));
        Check(oldReader.BasePanelSwatch == 3 && oldReader.BaseDressingSwatch == 4,
            "ignoring an unknown RGB block retains the legacy palette and geometry");
        byte[] invalidRgb = { 0x12, 0x07, 0x01, 0x80, 0x02, 0, 0, 0, 0 }; // 256 is neither swatch nor RGB
        Check(FailsCorrupt(Wrap(RawBody(invalidRgb))), "invalid RGB identities fail as corrupt");
        Check(FailsCorrupt(Wrap(RawBody(new byte[] { 0x12, 0x01, 0x01 }))),
            "a truncated RGB block cannot read outside its declared payload");
        var duplicateRgb = new List<byte>(customBlock); duplicateRgb.AddRange(customBlock);
        Check(FailsCorrupt(Wrap(RawBody(duplicateRgb.ToArray(), 2))), "duplicate RGB blocks are rejected");

        return total;
    }

    // ------------------------------------------------------------------
    // Fixtures
    // ------------------------------------------------------------------

    static ConfigurationModel BuildPlainModel()
    {
        var model = new ConfigurationModel { FinishApplied = true };
        model.Beams.Add(new BeamRecord { PartCode = 5, XMm = 0, YMm = 305, ZMm = 0, OrientIndex = 0 });
        model.Beams.Add(new BeamRecord { PartCode = 5, XMm = 88, YMm = 305, ZMm = 0, OrientIndex = 0 });
        model.Beams.Add(new BeamRecord { PartCode = 35, XMm = 44, YMm = 700, ZMm = 0, OrientIndex = 3 });
        model.Panels.Add(new PanelRecord { XMm = 100, YMm = 500, ZMm = 20, Axis = SlotAxis.PlusZ });
        model.Panels.Add(new PanelRecord { XMm = 200, YMm = 500, ZMm = 20, Axis = SlotAxis.PlusZ, SideMinus = true });
        model.Panels.Add(new PanelRecord { XMm = 300, YMm = 500, ZMm = 20, Axis = SlotAxis.PlusZ });
        return model;
    }

    static ConfigurationModel BuildColoredModel()
    {
        ConfigurationModel model = BuildPlainModel();
        model.BasePanelSwatch = 2;
        model.BaseDressingSwatch = 6;
        model.ColorGroups.Add(new ColorGroupRecord { Group = 1, Swatch = 4 });
        model.ColorGroups.Add(new ColorGroupRecord { Group = 3, Swatch = 8 });

        PanelRecord p0 = model.Panels[0];
        p0.Color = PartColor.InGroup(1);
        model.Panels[0] = p0;
        PanelRecord p1 = model.Panels[1];
        p1.Color = PartColor.Of(3);
        model.Panels[1] = p1;

        BeamRecord b1 = model.Beams[1];
        b1.Dressing = new List<DressingColorEntry>
        {
            new DressingColorEntry { Key = DressingKey.WholeFrame, Color = PartColor.Of(7) },
            new DressingColorEntry { Key = DressingKey.Make(2, 88f, DressingKind.CapSide), Color = PartColor.Of(5) },
            new DressingColorEntry { Key = DressingKey.Make(0, -132f, DressingKind.Veneer), Color = PartColor.InGroup(3) }
        };
        model.Beams[1] = b1;
        return model;
    }

    static ConfigurationModel StripColors(ConfigurationModel source)
    {
        var model = new ConfigurationModel { FinishApplied = source.FinishApplied };
        foreach (BeamRecord b in source.Beams)
        {
            BeamRecord copy = b;
            copy.Dressing = null;
            model.Beams.Add(copy);
        }
        foreach (PanelRecord p in source.Panels)
        {
            PanelRecord copy = p;
            copy.Color = default;
            model.Panels.Add(copy);
        }
        return model;
    }

    /// <summary>
    /// Raw body of a one-beam, one-panel code followed by ONE extension
    /// given as raw bytes (type, length, payload) — the byte layout of
    /// CONFIG_CODE_SCHEMA.md §2.2, assembled by hand so the reader is tested
    /// against the specification rather than against the writer.
    /// </summary>
    static byte[] RawBody(byte[] extension, byte extensionCount = 1)
    {
        using var ms = new MemoryStream();
        ms.WriteByte(0x00);   // flags
        ms.WriteByte(0x01);   // beamCount
        ms.WriteByte(0x01);   // panelCount
        ms.WriteByte(0x01);   // beam: part code 1 (V1)
        ms.WriteByte(0x00); ms.WriteByte(0x00); ms.WriteByte(0x00);   // x, y, z = 0
        ms.WriteByte(0x00);   // orientation 0
        ms.WriteByte(0x00); ms.WriteByte(0x00); ms.WriteByte(0x00);   // panel x, y, z = 0
        ms.WriteByte(0x00);   // +X, plus side
        ms.WriteByte(extensionCount);
        ms.Write(extension, 0, extension.Length);
        return ms.ToArray();
    }

    static string Wrap(byte[] body)
    {
        var payload = new byte[body.Length + 5];
        payload[0] = (byte)'N';
        payload[1] = (byte)'S';
        payload[2] = (byte)'C';
        payload[3] = ConfigurationCodec.SchemaVersion;
        payload[4] = 0;   // raw
        System.Buffer.BlockCopy(body, 0, payload, 5, body.Length);
        uint crc = ConfigurationCodec.Crc32(payload, 0, payload.Length);
        var final = new byte[payload.Length + 4];
        System.Buffer.BlockCopy(payload, 0, final, 0, payload.Length);
        final[payload.Length] = (byte)(crc & 0xFF);
        final[payload.Length + 1] = (byte)((crc >> 8) & 0xFF);
        final[payload.Length + 2] = (byte)((crc >> 16) & 0xFF);
        final[payload.Length + 3] = (byte)((crc >> 24) & 0xFF);
        return ConfigurationCodec.BytesToText(final);
    }

    static bool FailsCorrupt(string code)
    {
        try
        {
            ConfigurationCodec.Decode(code);
            return false;
        }
        catch (ConfigurationCodeException e)
        {
            return e.Failure == ConfigurationCodeException.Kind.Corrupt;
        }
    }
}
