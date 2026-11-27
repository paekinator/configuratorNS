using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

/// <summary>
/// Configuration code v1: <see cref="ConfigurationModel"/> ↔ "NS1-…" string.
///
/// Byte layout (see CONFIG_CODE_SCHEMA.md):
///   "NSC" | version (1) | compression (1: 0 raw, 1 deflate) | body | CRC32 (4, LE)
/// Body (possibly deflated):
///   flags varuint | beamCount varuint | panelCount varuint |
///   beams  { partCode varuint | x,y,z zigzag-varint mm | rot byte [0xFF → 3 × zigzag deci-euler] } |
///   panels { x,y,z zigzag-varint mm | axisSide byte (bits 0–2 axis, bit 3 side) } |
///   extensionCount varuint { type varuint | length varuint | bytes } — v1 writes none, skips unknown
/// Text: "NS1-" + Base64Url (RFC 4648 §5, no padding).
///
/// Canonical: records are sorted so the same scene always yields the same
/// code. World X/Z millimetres are kept as captured — a build imported in
/// Build mode must land on the same grid cells it was saved from. Y is
/// floor-referenced and likewise absolute.
///
/// All failures throw <see cref="ConfigurationCodeException"/> with a
/// human-readable message; <see cref="Validate"/> wraps that into a result.
/// </summary>
public static class ConfigurationCodec
{
    public const byte SchemaVersion = 1;
    public const string TextPrefix = "NS1-";

    const byte CompressionRaw = 0;
    const byte CompressionDeflate = 1;
    const byte RotEscape = 0xFF;

    /// <summary>Extension block: part colours and colour groups (see CONFIG_CODE_SCHEMA.md §2.6).</summary>
    public const uint ExtColor = 0x10;
    const byte ColorExtVersion = 1;

    /// <summary>
    /// Extension block: colour group NAMES (see CONFIG_CODE_SCHEMA.md §2.7).
    /// Its own block rather than a field in 0x10, so a reader that predates
    /// names keeps every colour and drops only the labels — bumping 0x10's
    /// version would have made it drop the colours too.
    /// </summary>
    public const uint ExtColorNames = 0x11;
    /// <summary>Complete colour overrides with varuint RGB identities. Legacy readers keep the 0x10 fallback.</summary>
    public const uint ExtCustomRgb = 0x12;
    public const uint ExtDecor = 0x20;
    const int MaxGroupNameBytes = 160;

    // ------------------------------------------------------------------
    // Public API
    // ------------------------------------------------------------------

    public static string Encode(ConfigurationModel model)
    {
        if (model == null)
            throw new ArgumentNullException(nameof(model));

        ConfigurationModel canon = Canonicalize(model);
        byte[] body = WriteBody(canon);

        byte compression = CompressionRaw;
        byte[] deflated = Deflate(body);
        if (deflated.Length < body.Length)
        {
            body = deflated;
            compression = CompressionDeflate;
        }

        using var ms = new MemoryStream(body.Length + 9);
        ms.WriteByte((byte)'N');
        ms.WriteByte((byte)'S');
        ms.WriteByte((byte)'C');
        ms.WriteByte(SchemaVersion);
        ms.WriteByte(compression);
        ms.Write(body, 0, body.Length);

        byte[] payload = ms.ToArray();
        uint crc = Crc32(payload, 0, payload.Length);

        var final = new byte[payload.Length + 4];
        Buffer.BlockCopy(payload, 0, final, 0, payload.Length);
        final[payload.Length] = (byte)(crc & 0xFF);
        final[payload.Length + 1] = (byte)((crc >> 8) & 0xFF);
        final[payload.Length + 2] = (byte)((crc >> 16) & 0xFF);
        final[payload.Length + 3] = (byte)((crc >> 24) & 0xFF);

        return TextPrefix + ToBase64Url(final);
    }

    public static ConfigurationModel Decode(string code)
    {
        byte[] bytes = TextToBytes(code);

        // 3 magic + 1 version + 1 compression + 4 crc = minimum shell.
        if (bytes.Length < 9)
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.BadFormat,
                "This code is too short to be a configuration code.");

        if (bytes[0] != (byte)'N' || bytes[1] != (byte)'S' || bytes[2] != (byte)'C')
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.BadFormat,
                "This is not a NEOSPACE configuration code (bad header).");

        byte version = bytes[3];
        if (version == 0 || version > SchemaVersion)
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.UnsupportedVersion,
                $"This code was made with a newer version of the configurator " +
                $"(schema v{version}, this build reads up to v{SchemaVersion}). Please update.");

        uint stored = (uint)(bytes[bytes.Length - 4]
                     | bytes[bytes.Length - 3] << 8
                     | bytes[bytes.Length - 2] << 16
                     | bytes[bytes.Length - 1] << 24);
        uint actual = Crc32(bytes, 0, bytes.Length - 4);
        if (stored != actual)
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.ChecksumMismatch,
                "The code is damaged (checksum mismatch) · it was probably " +
                "mistyped or truncated. Copy it again from the source.");

        byte compression = bytes[4];
        byte[] body;
        try
        {
            body = compression switch
            {
                CompressionRaw => Slice(bytes, 5, bytes.Length - 9),
                CompressionDeflate => Inflate(bytes, 5, bytes.Length - 9),
                _ => throw new ConfigurationCodeException(
                    ConfigurationCodeException.Kind.Corrupt,
                    $"Unknown compression method ({compression}).")
            };
        }
        catch (ConfigurationCodeException) { throw; }
        catch (Exception e)
        {
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.Corrupt,
                "The code's payload could not be decompressed.", e);
        }

        return ReadBody(body);
    }

    public static ConfigurationCodeValidation Validate(string code)
    {
        var result = new ConfigurationCodeValidation { Warnings = new List<string>() };
        try
        {
            result.Model = Decode(code);
        }
        catch (ConfigurationCodeException e)
        {
            result.IsValid = false;
            result.Error = e.Message;
            return result;
        }

        result.IsValid = true;
        foreach (BeamRecord b in result.Model.Beams)
        {
            if (PartRegistry.IsRetired(b.PartCode) &&
                PartRegistry.TryGetPart(b.PartCode, out string partId, out _))
            {
                string warning = $"Part {partId} is retired · it may not be placeable in this build.";
                if (!result.Warnings.Contains(warning))
                    result.Warnings.Add(warning);
            }
        }
        return result;
    }

    // ------------------------------------------------------------------
    // Canonicalization — same build, same bytes, always
    // ------------------------------------------------------------------

    static ConfigurationModel Canonicalize(ConfigurationModel model)
    {
        var canon = new ConfigurationModel
        {
            FinishApplied = model.FinishApplied,
            BasePanelSwatch = model.BasePanelSwatch,
            BaseDressingSwatch = model.BaseDressingSwatch
        };
        foreach (BeamRecord b in model.Beams)
        {
            BeamRecord copy = b;
            copy.Dressing = CanonicalDressing(b.Dressing);
            canon.Beams.Add(copy);
        }
        canon.Panels.AddRange(model.Panels);
        canon.Decor.AddRange(DecorRecord.Copy(model.Decor));

        // Groups: one entry per id, ascending (a later duplicate wins), with
        // the swatch AND the name that entry carried. The first version of
        // this copied only the swatch, and names silently vanished from every
        // code the moment they were introduced.
        var groups = new SortedDictionary<int, ColorGroupRecord>();
        foreach (ColorGroupRecord g in model.ColorGroups)
            groups[g.Group] = g;
        foreach (KeyValuePair<int, ColorGroupRecord> g in groups)
            canon.ColorGroups.Add(new ColorGroupRecord { Group = g.Key, Swatch = g.Value.Swatch, Name = g.Value.Name });

        // Keep world X/Z. Shifting min X/Z to 0 made every import land at
        // the origin (and could slide parts off the 88 mm lattice when the
        // minimum root was not a module multiple). Sort only, so the same
        // scene still encodes identically regardless of capture order.
        canon.Beams.Sort(CompareBeams);
        canon.Panels.Sort(ComparePanels);
        return canon;
    }

    /// <summary>Sorted copy with one entry per key and no default colours; null when nothing remains.</summary>
    static List<DressingColorEntry> CanonicalDressing(List<DressingColorEntry> entries)
    {
        if (entries == null || entries.Count == 0)
            return null;
        var byKey = new SortedDictionary<DressingKey, PartColor>();
        foreach (DressingColorEntry e in entries)
            if (!e.Color.IsDefault)
                byKey[e.Key] = e.Color;
        if (byKey.Count == 0)
            return null;
        var list = new List<DressingColorEntry>(byKey.Count);
        foreach (KeyValuePair<DressingKey, PartColor> pair in byKey)
            list.Add(new DressingColorEntry { Key = pair.Key, Color = pair.Value });
        return list;
    }

    static int CompareBeams(BeamRecord a, BeamRecord b)
    {
        int c = a.PartCode.CompareTo(b.PartCode); if (c != 0) return c;
        c = a.XMm.CompareTo(b.XMm); if (c != 0) return c;
        c = a.YMm.CompareTo(b.YMm); if (c != 0) return c;
        c = a.ZMm.CompareTo(b.ZMm); if (c != 0) return c;
        c = a.OrientIndex.CompareTo(b.OrientIndex); if (c != 0) return c;
        c = a.EulerXDeci.CompareTo(b.EulerXDeci); if (c != 0) return c;
        c = a.EulerYDeci.CompareTo(b.EulerYDeci); if (c != 0) return c;
        return a.EulerZDeci.CompareTo(b.EulerZDeci);
    }

    static int ComparePanels(PanelRecord a, PanelRecord b)
    {
        int c = a.XMm.CompareTo(b.XMm); if (c != 0) return c;
        c = a.YMm.CompareTo(b.YMm); if (c != 0) return c;
        c = a.ZMm.CompareTo(b.ZMm); if (c != 0) return c;
        c = ((byte)a.Axis).CompareTo((byte)b.Axis); if (c != 0) return c;
        return a.SideMinus.CompareTo(b.SideMinus);
    }

    // ------------------------------------------------------------------
    // Body
    // ------------------------------------------------------------------

    static byte[] WriteBody(ConfigurationModel model)
    {
        using var ms = new MemoryStream(16 + model.Beams.Count * 10 + model.Panels.Count * 8);

        WriteVarUInt(ms, model.FinishApplied ? 1u : 0u);   // flags, bit0 finish
        WriteVarUInt(ms, (uint)model.Beams.Count);
        WriteVarUInt(ms, (uint)model.Panels.Count);

        foreach (BeamRecord b in model.Beams)
        {
            if (!PartRegistry.TryGetPart(b.PartCode, out _, out _))
                throw new ArgumentException(
                    $"Beam has unregistered part code {b.PartCode} · add it to PartRegistry first.");

            WriteVarUInt(ms, (uint)b.PartCode);
            WriteVarInt(ms, b.XMm);
            WriteVarInt(ms, b.YMm);
            WriteVarInt(ms, b.ZMm);

            if (PoseQuantizer.IsValidOrientationIndex(b.OrientIndex))
            {
                ms.WriteByte((byte)b.OrientIndex);
            }
            else
            {
                ms.WriteByte(RotEscape);
                WriteVarInt(ms, b.EulerXDeci);
                WriteVarInt(ms, b.EulerYDeci);
                WriteVarInt(ms, b.EulerZDeci);
            }
        }

        foreach (PanelRecord p in model.Panels)
        {
            WriteVarInt(ms, p.XMm);
            WriteVarInt(ms, p.YMm);
            WriteVarInt(ms, p.ZMm);
            ms.WriteByte((byte)((byte)p.Axis | (p.SideMinus ? 0x08 : 0x00)));
        }

        // Extensions: additive blocks an older reader skips. The colour block
        // is written only when the design carries colour data — a palette-only
        // design encodes exactly as it did before colours existed (the golden
        // code stays frozen) — and the names block only when a group is named.
        byte[] decor = model.Decor.Count > 0 ? DecorRecordCodec.Encode(model.Decor) : null;
        uint decorBlocks = decor != null ? 1u : 0u;
        if (model.HasColorData)
        {
            byte[] colors = WriteColorExtension(model);
            byte[] names = HasGroupNames(model) ? WriteColorNames(model) : null;
            byte[] rgb = HasCustomColors(model) ? WriteColorExtension(model, extended: true) : null;
            WriteVarUInt(ms, (names != null ? 2u : 1u) + decorBlocks + (rgb != null ? 1u : 0u));
            WriteVarUInt(ms, ExtColor);
            WriteVarUInt(ms, (uint)colors.Length);
            ms.Write(colors, 0, colors.Length);
            if (names != null)
            {
                WriteVarUInt(ms, ExtColorNames);
                WriteVarUInt(ms, (uint)names.Length);
                ms.Write(names, 0, names.Length);
            }
            if (rgb != null)
            {
                WriteVarUInt(ms, ExtCustomRgb);
                WriteVarUInt(ms, (uint)rgb.Length);
                ms.Write(rgb, 0, rgb.Length);
            }
        }
        else
        {
            WriteVarUInt(ms, decorBlocks);
        }
        if (decor != null)
        {
            WriteVarUInt(ms, ExtDecor);
            WriteVarUInt(ms, (uint)decor.Length);
            ms.Write(decor, 0, decor.Length);
        }
        return ms.ToArray();
    }

    // ------------------------------------------------------------------
    // Extension 0x11 — colour group names
    //   count varuint { group varuint | byteLength varuint | UTF-8 bytes }
    // Groups in canonical (sorted) order; only named groups are listed.
    // ------------------------------------------------------------------

    static bool HasGroupNames(ConfigurationModel model)
    {
        foreach (ColorGroupRecord g in model.ColorGroups)
            if (!string.IsNullOrWhiteSpace(g.Name))
                return true;
        return false;
    }

    static byte[] WriteColorNames(ConfigurationModel model)
    {
        var named = new List<ColorGroupRecord>();
        foreach (ColorGroupRecord g in model.ColorGroups)
            if (!string.IsNullOrWhiteSpace(g.Name))
                named.Add(g);
        named.Sort((a, b) => a.Group.CompareTo(b.Group));

        using var ms = new MemoryStream(16 + named.Count * 24);
        WriteVarUInt(ms, (uint)named.Count);
        foreach (ColorGroupRecord g in named)
        {
            string name = g.Name.Trim();
            if (name.Length > PartColorGroups.MaxNameLength)
                name = name.Substring(0, PartColorGroups.MaxNameLength);
            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(name);
            WriteVarUInt(ms, GroupRef(g.Group));
            WriteVarUInt(ms, (uint)bytes.Length);
            ms.Write(bytes, 0, bytes.Length);
        }
        return ms.ToArray();
    }

    static void ReadColorNames(byte[] body, int start, int length, Dictionary<int, string> names)
    {
        int pos = start;
        int end = start + length;
        uint count = ReadVarUInt(body, ref pos);
        if (count > PartColorGroups.MaxGroupId)
            throw Corrupt("The code claims an implausible number of colour group names.");
        for (uint i = 0; i < count; i++)
        {
            uint group = ReadVarUInt(body, ref pos);
            uint byteLength = ReadVarUInt(body, ref pos);
            if (group == 0 || group > PartColorGroups.MaxGroupId)
                throw Corrupt($"Colour group name {i + 1} has an invalid group id ({group}).");
            if (byteLength > MaxGroupNameBytes || pos + byteLength > end)
                throw Corrupt($"Colour group name {i + 1} runs past its block.");
            names[(int)group] = System.Text.Encoding.UTF8.GetString(body, pos, (int)byteLength);
            pos += (int)byteLength;
        }
        if (pos > end)
            throw Corrupt("The colour names block runs past its declared length.");
    }

    // ------------------------------------------------------------------
    // Extension 0x10 — part colours
    //   version (1) | basePanel byte | baseDressing byte |
    //   groupCount varuint { group varuint | swatch byte } |
    //   panelColorCount varuint { panelIndex varuint | group varuint | swatch byte } |
    //   dressingColorCount varuint { beamIndex varuint | face byte | slotMm zigzag |
    //                                kind byte | group varuint | swatch byte }
    // Indices refer to the canonical (sorted) beam and panel lists.
    // ------------------------------------------------------------------

    static bool HasCustomColors(ConfigurationModel model)
    {
        if (PartColor.IsCustomSwatch(model.BasePanelSwatch) || PartColor.IsCustomSwatch(model.BaseDressingSwatch)) return true;
        foreach (ColorGroupRecord group in model.ColorGroups)
            if (PartColor.IsCustomSwatch(group.Swatch)) return true;
        foreach (PanelRecord panel in model.Panels)
            if (PartColor.IsCustomSwatch(panel.Color.Swatch)) return true;
        foreach (BeamRecord beam in model.Beams)
            if (beam.Dressing != null)
                foreach (DressingColorEntry entry in beam.Dressing)
                    if (PartColor.IsCustomSwatch(entry.Color.Swatch)) return true;
        return false;
    }

    // 0x12 v1 has the 0x10 v1 layout with swatch bytes widened to varuint.
    // It replaces colour values after all legacy blocks are read; group names
    // attach afterwards. Thus block order cannot lose custom RGB or names.
    static byte[] WriteColorExtension(ConfigurationModel model, bool extended = false)
    {
        using var ms = new MemoryStream(64);
        ms.WriteByte(ColorExtVersion);
        WriteSwatch(ms, model.BasePanelSwatch, extended);
        WriteSwatch(ms, model.BaseDressingSwatch, extended);

        WriteVarUInt(ms, (uint)model.ColorGroups.Count);
        foreach (ColorGroupRecord g in model.ColorGroups)
        {
            if (g.Group <= 0 || g.Group > PartColorGroups.MaxGroupId)
                throw new ArgumentException($"Colour group id {g.Group} is out of range.");
            WriteVarUInt(ms, (uint)g.Group);
            WriteSwatch(ms, g.Swatch, extended);
        }

        uint panelColors = 0;
        foreach (PanelRecord p in model.Panels)
            if (!p.Color.IsDefault)
                panelColors++;
        WriteVarUInt(ms, panelColors);
        for (int i = 0; i < model.Panels.Count; i++)
        {
            PartColor c = model.Panels[i].Color;
            if (c.IsDefault)
                continue;
            WriteVarUInt(ms, (uint)i);
            WriteVarUInt(ms, GroupRef(c.Group));
            WriteSwatch(ms, c.Swatch, extended);
        }

        uint dressingColors = 0;
        foreach (BeamRecord b in model.Beams)
            if (b.Dressing != null)
                dressingColors += (uint)b.Dressing.Count;
        WriteVarUInt(ms, dressingColors);
        for (int i = 0; i < model.Beams.Count; i++)
        {
            List<DressingColorEntry> entries = model.Beams[i].Dressing;
            if (entries == null)
                continue;
            foreach (DressingColorEntry e in entries)
            {
                WriteVarUInt(ms, (uint)i);
                ms.WriteByte(e.Key.Face);
                WriteVarInt(ms, e.Key.SlotMm);
                ms.WriteByte(e.Key.Kind);
                WriteVarUInt(ms, GroupRef(e.Color.Group));
                WriteSwatch(ms, e.Color.Swatch, extended);
            }
        }
        return ms.ToArray();
    }

    static byte SwatchByte(int code)
    {
        // Custom preview colours degrade to the permanent ivory swatch in
        // older builds. The exact RGB always travels in extension 0x12.
        if (PartColor.IsCustomSwatch(code)) return 1;
        if (code < 0 || code > 255)
            throw new ArgumentException($"Swatch code {code} is out of range.");
        return (byte)code;
    }

    static void WriteSwatch(Stream stream, int code, bool extended)
    {
        if (!extended) { stream.WriteByte(SwatchByte(code)); return; }
        if (!PartColor.IsCustomSwatch(code) && (code < 0 || code > 255))
            throw new ArgumentException($"Swatch code {code} is not a palette or RGB identity.");
        WriteVarUInt(stream, (uint)code);
    }

    static int ReadSwatch(byte[] body, ref int pos, bool extended)
    {
        if (!extended) return ReadByte(body, ref pos);
        int start = pos;
        uint value = ReadVarUInt(body, ref pos);
        if (pos - start > 4 || value > int.MaxValue || (value > 255 && !PartColor.IsCustomSwatch((int)value)))
            throw Corrupt("A custom colour has an invalid RGB identity.");
        return (int)value;
    }

    static uint GroupRef(int group)
    {
        if (group < 0 || group > PartColorGroups.MaxGroupId)
            throw new ArgumentException($"Colour group id {group} is out of range.");
        return (uint)group;
    }

    static void ReadColorExtension(byte[] body, int start, int length, ConfigurationModel model, bool extended = false)
    {
        int pos = start;
        int end = start + length;

        // A newer layout of this block: colours are cosmetic, the design
        // itself still loads — on the palette.
        if (ReadByte(body, ref pos) != ColorExtVersion)
            return;

        if (extended)
        {
            model.ColorGroups.Clear();
            for (int i = 0; i < model.Panels.Count; i++)
            {
                PanelRecord panel = model.Panels[i]; panel.Color = default; model.Panels[i] = panel;
            }
            for (int i = 0; i < model.Beams.Count; i++)
            {
                BeamRecord beam = model.Beams[i]; beam.Dressing = null; model.Beams[i] = beam;
            }
        }
        model.BasePanelSwatch = ReadSwatch(body, ref pos, extended);
        model.BaseDressingSwatch = ReadSwatch(body, ref pos, extended);

        uint groups = ReadVarUInt(body, ref pos);
        if (groups > PartColorGroups.MaxGroupId)
            throw Corrupt("The code claims an implausible number of colour groups.");
        for (uint i = 0; i < groups; i++)
        {
            uint id = ReadVarUInt(body, ref pos);
            int swatch = ReadSwatch(body, ref pos, extended);
            if (id == 0 || id > PartColorGroups.MaxGroupId)
                throw Corrupt($"Colour group {i + 1} has an invalid id ({id}).");
            model.ColorGroups.Add(new ColorGroupRecord { Group = (int)id, Swatch = swatch });
        }

        uint panelColors = ReadVarUInt(body, ref pos);
        if (panelColors > (uint)model.Panels.Count)
            throw Corrupt("The code colours more panels than it contains.");
        for (uint i = 0; i < panelColors; i++)
        {
            uint index = ReadVarUInt(body, ref pos);
            uint group = ReadVarUInt(body, ref pos);
            int swatch = ReadSwatch(body, ref pos, extended);
            if (index >= (uint)model.Panels.Count || group > PartColorGroups.MaxGroupId)
                throw Corrupt($"Panel colour {i + 1} refers to a panel the code does not contain.");
            PanelRecord p = model.Panels[(int)index];
            p.Color = new PartColor { Group = (int)group, Swatch = swatch };
            model.Panels[(int)index] = p;
        }

        uint dressingColors = ReadVarUInt(body, ref pos);
        if (dressingColors > 100_000)
            throw Corrupt("The code claims an implausible number of coloured veneers.");
        for (uint i = 0; i < dressingColors; i++)
        {
            uint index = ReadVarUInt(body, ref pos);
            byte face = ReadByte(body, ref pos);
            int slotMm = ReadVarInt(body, ref pos);
            byte kind = ReadByte(body, ref pos);
            uint group = ReadVarUInt(body, ref pos);
            int swatch = ReadSwatch(body, ref pos, extended);
            if (index >= (uint)model.Beams.Count || group > PartColorGroups.MaxGroupId)
                throw Corrupt($"Veneer colour {i + 1} refers to a beam the code does not contain.");
            BeamRecord b = model.Beams[(int)index];
            if (b.Dressing == null)
                b.Dressing = new List<DressingColorEntry>();
            b.Dressing.Add(new DressingColorEntry
            {
                Key = new DressingKey { Face = face, SlotMm = slotMm, Kind = kind },
                Color = new PartColor { Group = (int)group, Swatch = swatch }
            });
            model.Beams[(int)index] = b;
        }

        if (pos > end || (extended && pos != end))
            throw Corrupt("The colour block runs past its declared length.");
    }

    static ConfigurationCodeException Corrupt(string message) =>
        new ConfigurationCodeException(ConfigurationCodeException.Kind.Corrupt, message);

    static ConfigurationModel ReadBody(byte[] body)
    {
        var model = new ConfigurationModel();
        int pos = 0;

        uint flags = ReadVarUInt(body, ref pos);
        model.FinishApplied = (flags & 1u) != 0;

        uint beamCount = ReadVarUInt(body, ref pos);
        uint panelCount = ReadVarUInt(body, ref pos);
        if (beamCount > 100_000 || panelCount > 100_000)
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.Corrupt,
                "The code claims an implausible number of parts.");

        for (uint i = 0; i < beamCount; i++)
        {
            var b = new BeamRecord
            {
                PartCode = (int)ReadVarUInt(body, ref pos),
                XMm = ReadVarInt(body, ref pos),
                YMm = ReadVarInt(body, ref pos),
                ZMm = ReadVarInt(body, ref pos)
            };

            byte rot = ReadByte(body, ref pos);
            if (rot == RotEscape)
            {
                b.OrientIndex = -1;
                b.EulerXDeci = ReadVarInt(body, ref pos);
                b.EulerYDeci = ReadVarInt(body, ref pos);
                b.EulerZDeci = ReadVarInt(body, ref pos);
            }
            else if (PoseQuantizer.IsValidOrientationIndex(rot))
            {
                b.OrientIndex = rot;
            }
            else
            {
                throw new ConfigurationCodeException(
                    ConfigurationCodeException.Kind.Corrupt,
                    $"Beam {i + 1} has an invalid rotation code ({rot}).");
            }

            if (!PartRegistry.TryGetPart(b.PartCode, out _, out _))
                throw new ConfigurationCodeException(
                    ConfigurationCodeException.Kind.Corrupt,
                    $"The code contains a part this version doesn't know (part code {b.PartCode}). " +
                    "It may have been made with a newer catalogue.");

            model.Beams.Add(b);
        }

        for (uint i = 0; i < panelCount; i++)
        {
            var p = new PanelRecord
            {
                XMm = ReadVarInt(body, ref pos),
                YMm = ReadVarInt(body, ref pos),
                ZMm = ReadVarInt(body, ref pos)
            };

            byte axisSide = ReadByte(body, ref pos);
            int axis = axisSide & 0x07;
            if (axis > 5)
                throw new ConfigurationCodeException(
                    ConfigurationCodeException.Kind.Corrupt,
                    $"Panel {i + 1} has an invalid slot axis ({axis}).");
            p.Axis = (SlotAxis)axis;
            p.SideMinus = (axisSide & 0x08) != 0;

            model.Panels.Add(p);
        }

        // Extensions: the colour and names blocks are read, anything else is
        // skipped (forward compatibility). Names attach to groups after the
        // loop, so the two blocks may arrive in either order.
        Dictionary<int, string> names = null;
        byte[] customRgb = null;
        uint extCount = ReadVarUInt(body, ref pos);
        for (uint i = 0; i < extCount; i++)
        {
            uint type = ReadVarUInt(body, ref pos);
            uint length = ReadVarUInt(body, ref pos);
            if (pos + length > body.Length)
                throw new ConfigurationCodeException(
                    ConfigurationCodeException.Kind.Corrupt,
                    "An extension block runs past the end of the code.");
            if (type == ExtColor)
                ReadColorExtension(body, pos, (int)length, model);
            else if (type == ExtColorNames)
                ReadColorNames(body, pos, (int)length, names ??= new Dictionary<int, string>());
            else if (type == ExtCustomRgb)
            {
                if (customRgb != null) throw Corrupt("The code contains duplicate custom colour blocks.");
                customRgb = Slice(body, pos, (int)length);
            }
            else if (type == ExtDecor)
                model.Decor.AddRange(DecorRecordCodec.Decode(Slice(body, pos, (int)length)));
            pos += (int)length;
        }

        if (customRgb != null)
            ReadColorExtension(customRgb, 0, customRgb.Length, model, extended: true);
        if (names != null)
        {
            // A name for a group the colour block does not list is dropped:
            // a name is a label on a group, never a group of its own.
            for (int i = 0; i < model.ColorGroups.Count; i++)
            {
                if (!names.TryGetValue(model.ColorGroups[i].Group, out string name) || string.IsNullOrWhiteSpace(name))
                    continue;
                ColorGroupRecord g = model.ColorGroups[i];
                g.Name = name;
                model.ColorGroups[i] = g;
            }
        }

        return model;
    }

    // ------------------------------------------------------------------
    // Primitives
    // ------------------------------------------------------------------

    static void WriteVarUInt(Stream s, uint value)
    {
        while (value >= 0x80)
        {
            s.WriteByte((byte)(value | 0x80));
            value >>= 7;
        }
        s.WriteByte((byte)value);
    }

    static void WriteVarInt(Stream s, int value) =>
        WriteVarUInt(s, (uint)((value << 1) ^ (value >> 31)));   // zigzag

    static uint ReadVarUInt(byte[] data, ref int pos)
    {
        uint value = 0;
        int shift = 0;
        while (true)
        {
            byte b = ReadByte(data, ref pos);
            value |= (uint)(b & 0x7F) << shift;
            if ((b & 0x80) == 0)
                return value;
            shift += 7;
            if (shift > 28)
                throw new ConfigurationCodeException(
                    ConfigurationCodeException.Kind.Corrupt,
                    "A number in the code is malformed.");
        }
    }

    static int ReadVarInt(byte[] data, ref int pos)
    {
        uint raw = ReadVarUInt(data, ref pos);
        return (int)(raw >> 1) ^ -(int)(raw & 1);                // un-zigzag
    }

    static byte ReadByte(byte[] data, ref int pos)
    {
        if (pos >= data.Length)
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.Corrupt,
                "The code ends unexpectedly · it looks truncated.");
        return data[pos++];
    }

    static byte[] Slice(byte[] data, int offset, int count)
    {
        var result = new byte[count];
        Buffer.BlockCopy(data, offset, result, 0, count);
        return result;
    }

    static byte[] Deflate(byte[] data)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, leaveOpen: true))
            deflate.Write(data, 0, data.Length);
        return output.ToArray();
    }

    static byte[] Inflate(byte[] data, int offset, int count)
    {
        using var input = new MemoryStream(data, offset, count);
        using var inflate = new DeflateStream(input, CompressionMode.Decompress);
        using var output = new MemoryStream();
        inflate.CopyTo(output);
        return output.ToArray();
    }

    // ------------------------------------------------------------------
    // Text form — Base64Url without padding (RFC 4648 §5)
    // ------------------------------------------------------------------

    static string ToBase64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Internal for the self-test, which crafts tampered payloads.</summary>
    internal static string BytesToText(byte[] bytes) => TextPrefix + ToBase64Url(bytes);

    internal static byte[] TextToBytes(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.BadFormat,
                "The code is empty.");

        code = code.Trim();
        if (!code.StartsWith(TextPrefix, StringComparison.Ordinal))
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.BadFormat,
                $"Configuration codes start with \"{TextPrefix}\".");

        string b64 = code.Substring(TextPrefix.Length)
            .Replace('-', '+').Replace('_', '/');
        switch (b64.Length % 4)
        {
            case 2: b64 += "=="; break;
            case 3: b64 += "="; break;
            case 1:
                throw new ConfigurationCodeException(
                    ConfigurationCodeException.Kind.BadFormat,
                    "The code has an impossible length · part of it is missing.");
        }

        try
        {
            return Convert.FromBase64String(b64);
        }
        catch (FormatException e)
        {
            throw new ConfigurationCodeException(
                ConfigurationCodeException.Kind.BadFormat,
                "The code contains characters that don't belong in a configuration code.", e);
        }
    }

    /// <summary>Internal for the self-test (recomputing CRCs of tampered payloads).</summary>
    internal static uint Crc32(byte[] data, int offset, int count)
    {
        uint crc = 0xFFFFFFFFu;
        for (int i = offset; i < offset + count; i++)
        {
            crc ^= data[i];
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
        }
        return ~crc;
    }
}

public sealed class ConfigurationCodeException : Exception
{
    public enum Kind
    {
        BadFormat,           // not a code at all (prefix, characters, length)
        UnsupportedVersion,  // made by a newer schema
        ChecksumMismatch,    // typo / truncation
        Corrupt              // structurally broken payload
    }

    public Kind Failure { get; }

    public ConfigurationCodeException(Kind kind, string message, Exception inner = null)
        : base(message, inner)
    {
        Failure = kind;
    }
}

public struct ConfigurationCodeValidation
{
    public bool IsValid;
    public string Error;                 // set when invalid
    public List<string> Warnings;        // retired parts etc.
    public ConfigurationModel Model;     // set when valid
}
