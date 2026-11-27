using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// The colour system of the Finish: named catalogue swatches, opaque custom
/// RGB colours, and the design palette (one colour per material role).
///
/// The roles come from the owner's reference designs: PANELS carry the
/// colour field, VENEERS AND CAPS outline it — the palette is a coordinated
/// pair, never one colour painted on everything. Every part without a
/// colour of its own (see <see cref="PartColor"/>) wears the palette.
///
/// Two palettes live here. The in-memory pair (<see cref="PanelSwatchId"/>,
/// <see cref="DressingSwatchId"/>) is the OPEN DESIGN's palette: it travels
/// in the design code, is one undo step per change (BuildHistory snapshots
/// it), and a loaded design brings its own through
/// <see cref="ApplyDesignPalette"/>. PlayerPrefs hold only the user's
/// PREFERRED palette: the startup default and what a new, empty design
/// starts from (<see cref="ResetToPreferred"/>). Picking a swatch in the
/// Design palette (<see cref="SetPanelSwatch"/>, <see cref="SetDressingSwatch"/>)
/// sets both; opening a design never touches the preference. Space Mode
/// never changes either: placed designs carry their colours frozen in.
///
/// Materials are created once per swatch at runtime from the URP Lit shader
/// (matte, near-zero gloss, like the physical powder-coated plates). The
/// "Frost" swatch is the semi-translucent matte polycarbonate board from
/// the reference images — panels only. Feet are always black.
/// </summary>
public static class FinishStyle
{
    public struct Swatch
    {
        public string Id;
        public string Label;
        public Color Color;
        public bool Frosted;    // translucent matte polycarbonate (panels only)
        public bool PanelOnly;

        /// <summary>
        /// Permanent number stored in configuration codes and history for a
        /// part coloured individually (see <see cref="PartColor"/>). Like
        /// PartRegistry ids: assigned once, never reused. 0 = unset.
        /// </summary>
        public int Code;
    }

    // ------------------------------------------------------------------
    // Catalogue (owner's exact colours first, the rest from the reference
    // designs: green lockers, blush bunk room, USM silver, black frames)
    // ------------------------------------------------------------------

    public static readonly Swatch[] Swatches =
    {
        new Swatch { Id = "ivory",    Label = "Ivory",    Color = Hex(0xFF, 0xFF, 0xF4), Code = 1 },
        new Swatch { Id = "frost",    Label = "Frost",    Color = new Color(0.906f, 0.937f, 0.953f, 0.45f), Frosted = true, PanelOnly = true, Code = 2 },
        new Swatch { Id = "sky",      Label = "Sky",      Color = Hex(0xC4, 0xE7, 0xF7), Code = 3 },
        new Swatch { Id = "sage",     Label = "Sage",     Color = Hex(0xAB, 0xC4, 0xB2), Code = 4 },
        new Swatch { Id = "blush",    Label = "Blush",    Color = Hex(0xE9, 0xCF, 0xC7), Code = 5 },
        new Swatch { Id = "cognac",   Label = "Cognac",   Color = Hex(0x83, 0x43, 0x33), Code = 6 },
        new Swatch { Id = "silver",   Label = "Silver",   Color = Hex(0xC8, 0xCC, 0xD0), Code = 7 },
        new Swatch { Id = "charcoal", Label = "Charcoal", Color = Hex(0x33, 0x30, 0x2D), Code = 8 },
    };

    // ------------------------------------------------------------------
    // Swatch codes (per-part colours store these, never the ids)
    // ------------------------------------------------------------------

    public static bool TryFind(string id, out Swatch swatch)
    {
        if (TryCustomColorCode(id, out int custom))
            return TryFindByCode(custom, out swatch);
        foreach (Swatch s in Swatches)
            if (s.Id == id)
            {
                swatch = s;
                return true;
            }
        swatch = default;
        return false;
    }

    public static bool TryFindByCode(int code, out Swatch swatch)
    {
        if (IsCustomColorCode(code))
        {
            string hex = "#" + (code & 0xFFFFFF).ToString("X6");
            swatch = new Swatch
            {
                Id = hex, Label = hex, Code = code,
                Color = Hex((code >> 16) & 255, (code >> 8) & 255, code & 255)
            };
            return true;
        }
        if (code > 0)
            foreach (Swatch s in Swatches)
                if (s.Code == code)
                {
                    swatch = s;
                    return true;
                }
        swatch = default;
        return false;
    }

    /// <summary>
    /// Opaque custom RGB for palettes, PartColor.Of, or colour groups. Accepts #RRGGBB or RRGGBB.
    /// The deterministic integer survives history, copies and saved configuration codes.
    /// </summary>
    public static int CustomColorCode(string hex) => TryCustomColorCode(hex, out int code)
        ? code : throw new FormatException("Enter six hex digits, for example #3A7BD5.");

    /// <summary>Short alias for <see cref="CustomColorCode"/> used by design generators.</summary>
    public static int CustomCode(string hex) => CustomColorCode(hex);

    public static bool TryCustomColorCode(string hex, out int code) => PartColor.TryCustomSwatch(hex, out code);
    public static bool IsCustomColorCode(int code) => PartColor.IsCustomSwatch(code);

    /// <summary>Permanent code of a swatch id; 0 for an unknown id.</summary>
    public static int CodeOf(string id) => TryFind(id, out Swatch s) ? s.Code : 0;

    /// <summary>Swatch id for a code; null for 0 or an unknown code.</summary>
    public static string IdOf(int code) => TryFindByCode(code, out Swatch s) ? s.Id : null;

    /// <summary>Display label for a code; "Palette" for 0, "Unknown colour" for a code this build lacks.</summary>
    public static string LabelOf(int code)
    {
        if (code == 0) return "Palette";
        return TryFindByCode(code, out Swatch s) ? s.Label : "Unknown colour";
    }

    const string DefaultPanel = "ivory";
    const string DefaultDressing = "cognac";

    // The user's PREFERRED palette (startup default, start of every new
    // design). Written only by the swatch pickers, never by a design load.
    const string PanelPrefKey = "Finish.PanelSwatch";
    const string DressingPrefKey = "Finish.DressingSwatch";

    static Color Hex(int r, int g, int b) => new Color(r / 255f, g / 255f, b / 255f, 1f);

    // ------------------------------------------------------------------
    // Selection: the open design's palette
    // ------------------------------------------------------------------

    /// <summary>Raised after either slot of the palette changes.</summary>
    public static event Action Changed;

    static string _panelId;
    static string _dressingId;

    /// <summary>The open design's panel swatch id; the preferred one until a design or a pick sets it.</summary>
    public static string PanelSwatchId
    {
        get
        {
            if (_panelId == null)
                _panelId = PlayerPrefs.GetString(PanelPrefKey, DefaultPanel);
            return _panelId;
        }
    }

    /// <summary>The open design's veneer-and-cap swatch id; the preferred one until a design or a pick sets it.</summary>
    public static string DressingSwatchId
    {
        get
        {
            if (_dressingId == null)
                _dressingId = PlayerPrefs.GetString(DressingPrefKey, DefaultDressing);
            return _dressingId;
        }
    }

    /// <summary>Swatch code of the open design's panel slot (what codes and history store); 0 for an unknown id.</summary>
    public static int PanelSwatchCode => CodeOf(PanelSwatchId);

    /// <summary>Swatch code of the open design's veneer-and-cap slot; 0 for an unknown id.</summary>
    public static int DressingSwatchCode => CodeOf(DressingSwatchId);

    public static Swatch PanelSwatch => Find(PanelSwatchId, DefaultPanel);
    public static Swatch DressingSwatch => Find(DressingSwatchId, DefaultDressing);

    static Swatch Find(string id, string fallback)
    {
        if (TryFind(id, out Swatch selected)) return selected;
        if (TryFind(fallback, out Swatch backup)) return backup;
        return Swatches[0];
    }

    /// <summary>
    /// The user picks a panel swatch in the Design palette: the open design
    /// takes it, and it becomes the preferred panel swatch for new designs.
    /// The caller records the undo step (BuildHistory.NotifyChanged).
    /// </summary>
    public static void SetPanelSwatch(string id)
    {
        if (TryFind(id, out Swatch choice)) id = choice.Id;
        if (PanelSwatchId == id)
            return;
        _panelId = id;
        PlayerPrefs.SetString(PanelPrefKey, id);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// The user picks a veneer-and-cap swatch in the Design palette: the open
    /// design takes it, and it becomes the preferred dressing swatch for new
    /// designs. The caller records the undo step.
    /// </summary>
    public static void SetDressingSwatch(string id)
    {
        if (TryFind(id, out Swatch choice)) id = choice.Id;
        if (DressingSwatchId == id)
            return;
        _dressingId = id;
        PlayerPrefs.SetString(DressingPrefKey, id);
        PlayerPrefs.Save();
        Changed?.Invoke();
    }

    /// <summary>
    /// The open design's palette becomes this pair (swatch codes; 0 or an
    /// unknown code leaves that slot alone): a loaded design's own palette,
    /// or the pair a history step was taken with. In memory only — the
    /// user's preferred palette in PlayerPrefs is not touched, so opening
    /// someone else's design never changes what the next new design starts
    /// from. Raised once when anything changed.
    /// </summary>
    public static void ApplyDesignPalette(int panelCode, int dressingCode)
    {
        string panelId = IdOf(panelCode) ?? PanelSwatchId;
        string dressingId = IdOf(dressingCode) ?? DressingSwatchId;
        if (PanelSwatchId == panelId && DressingSwatchId == dressingId)
            return;
        _panelId = panelId;
        _dressingId = dressingId;
        Changed?.Invoke();
    }

    /// <summary>
    /// A new, empty design starts from the user's preferred palette: reload
    /// the pair from PlayerPrefs (ivory and cognac when nothing was ever
    /// picked). Called when the build is cleared; undo of the clear brings
    /// the previous design's palette back through its history snapshot.
    /// </summary>
    public static void ResetToPreferred()
    {
        string panelId = PlayerPrefs.GetString(PanelPrefKey, DefaultPanel);
        string dressingId = PlayerPrefs.GetString(DressingPrefKey, DefaultDressing);
        if (PanelSwatchId == panelId && DressingSwatchId == dressingId)
            return;
        _panelId = panelId;
        _dressingId = dressingId;
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------
    // Materials (one runtime material per swatch and use)
    // ------------------------------------------------------------------

    static readonly Dictionary<string, Material> _panelMats = new Dictionary<string, Material>();
    static readonly Dictionary<string, Material> _dressingMats = new Dictionary<string, Material>();

    public static Material PanelMaterial => PanelMaterialFor(PanelSwatch);
    public static Material DressingMaterial => DressingMaterialFor(DressingSwatch);

    /// <summary>Panel material for a resolved swatch code; 0 (or unknown) = the palette's panel material.</summary>
    public static Material PanelMaterialFor(int code) =>
        TryFindByCode(code, out Swatch s) ? PanelMaterialFor(s) : PanelMaterial;

    /// <summary>Dressing material for a resolved swatch code; 0 (or unknown) = the palette's dressing material.</summary>
    public static Material DressingMaterialFor(int code) =>
        TryFindByCode(code, out Swatch s) ? DressingMaterialFor(s) : DressingMaterial;

    static Material _footMat;

    /// <summary>
    /// The Foot never follows the palette: it is universally black in the
    /// physical system, like a plinth under any colour scheme.
    /// </summary>
    public static Material FootMaterial
    {
        get
        {
            if (_footMat == null)
            {
                _footMat = CreateMatte(new Color(0.09f, 0.088f, 0.085f), 0.28f);
                _footMat.name = "FinishFoot_Black";
            }
            return _footMat;
        }
    }

    static Material PanelMaterialFor(in Swatch s)
    {
        if (_panelMats.TryGetValue(s.Id, out Material mat) && mat != null)
            return mat;
        mat = s.Frosted ? CreateFrosted(s) : CreateMatte(s.Color, 0.22f);
        mat.name = $"FinishPanel_{s.Id}";
        _panelMats[s.Id] = mat;
        return mat;
    }

    static Material DressingMaterialFor(in Swatch s)
    {
        if (_dressingMats.TryGetValue(s.Id, out Material mat) && mat != null)
            return mat;
        mat = CreateMatte(s.Color, 0.3f);
        mat.name = $"FinishDressing_{s.Id}";
        _dressingMats[s.Id] = mat;
        return mat;
    }

    static Material CreateMatte(Color color, float smoothness)
    {
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        color.a = 1f;
        mat.SetColor("_BaseColor", color);
        mat.SetFloat("_Smoothness", smoothness);
        mat.SetFloat("_Metallic", 0f);
        return mat;
    }

    /// <summary>
    /// Semi-translucent matte polycarbonate, soft sheen, ~45% opacity.
    ///
    /// The transparent surface setup ships as a SAVED material asset
    /// (Resources/Finish/FrostedPanel) and runtime only tints a copy. This is
    /// load-bearing for WebGL: builds strip every shader variant that no
    /// serialized asset references, so a transparent URP Lit material
    /// assembled purely from code renders opaque in the build — while the
    /// editor, which keeps all variants, shows it correctly.
    /// </summary>
    static Material CreateFrosted(in Swatch s)
    {
        Material template = Resources.Load<Material>("Finish/FrostedPanel");
        if (template != null)
        {
            var tinted = new Material(template);
            tinted.SetColor("_BaseColor", s.Color);
            return tinted;
        }

        // Fallback (asset missing): same setup from code — fine in the
        // editor, opaque on WebGL.
        var mat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        mat.SetColor("_BaseColor", s.Color);
        mat.SetFloat("_Smoothness", 0.38f);
        mat.SetFloat("_Metallic", 0f);
        mat.SetFloat("_Surface", 1f);
        mat.SetFloat("_Blend", 0f);
        mat.SetFloat("_SrcBlend", (float)BlendMode.SrcAlpha);
        mat.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
        mat.SetFloat("_ZWrite", 0f);
        mat.SetFloat("_AlphaClip", 0f);
        mat.SetOverrideTag("RenderType", "Transparent");
        mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
        mat.renderQueue = (int)RenderQueue.Transparent;
        return mat;
    }
}
