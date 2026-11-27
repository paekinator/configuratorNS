using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A soft drop shadow for a panel, drawn BEHIND the panel's own fill.
///
/// The panels used to get their shadow from a child Image holding the Evo
/// shadow sprite. A child draws after its parent, so that shadow was painted
/// ON TOP of the panel's white fill — and because the sprite was stretched
/// rather than sliced, its soft edge grew with the panel. On a 760-unit card
/// the falloff reached 150 units into the card, which is the grey band and
/// the lighter "window inside a window" visible in every white card.
///
/// This puts the shadow in the panel's OWN mesh instead, ahead of the panel's
/// vertices: one graphic, one draw call, the shadow first and the fill over
/// it. Nothing is added to the hierarchy, so there is no sibling to keep in
/// order when a dialog calls SetAsLastSibling, no extra child for a layout
/// group to trip over, and the shadow fades with the panel under a
/// CanvasGroup for free.
///
/// The geometry is a set of concentric rounded rectangles around the panel's
/// outline, fading out along a smoothstep; the vertices sample the centre of
/// the panel's sprite, which is solid, so only their colour matters.
///
/// The panel must be OPAQUE: the shadow extends under it. Translucent chrome
/// (the utility rail) keeps its plain uGUI Shadow.
/// </summary>
[DisallowMultipleComponent]
public sealed class UISoftShadow : BaseMeshEffect
{
    /// <summary>
    /// The mockup's one shadow is "0 10px 32px" at about 11% — a wide, faint
    /// pool below the surface rather than a hard edge all round it.
    /// </summary>
    public static readonly Color DefaultColor = new Color(0.07f, 0.07f, 0.07f, 0.17f);
    public const float DefaultBlur = 34f;
    public const float DefaultDrop = 9f;

    [Tooltip("Shadow colour; alpha is its strength at the panel's edge.")]
    public Color color = DefaultColor;

    [Tooltip("Width of the soft edge, in canvas units.")]
    public float blur = DefaultBlur;

    [Tooltip("How far the shadow sits below the panel, in canvas units.")]
    public float drop = DefaultDrop;

    [Tooltip("Corner radius of the panel. Negative: read it from the panel's sliced Image.")]
    public float cornerRadius = -1f;

    const int Rings = 7;
    const int Segments = 6;                       // per corner
    const int RingSize = 4 * (Segments + 1);

    static readonly List<UIVertex> Existing = new List<UIVertex>();
    static readonly List<UIVertex> Output = new List<UIVertex>();
    static readonly Vector2[] Inner = new Vector2[RingSize];
    static readonly Vector2[] Outer = new Vector2[RingSize];

    /// <summary>
    /// Give <paramref name="panel"/> a shadow sized for it. <paramref name="scale"/>
    /// shrinks the whole thing for small surfaces — a pill wants about a third
    /// of what a card wants, or the shadow is taller than the pill.
    /// </summary>
    public static UISoftShadow Attach(GameObject panel, float scale = 1f)
    {
        if (panel == null || panel.GetComponent<Graphic>() == null)
            return null;

        if (!panel.TryGetComponent(out UISoftShadow shadow))
            shadow = panel.AddComponent<UISoftShadow>();

        scale = Mathf.Clamp(scale, 0.1f, 2f);
        shadow.blur = DefaultBlur * scale;
        shadow.drop = DefaultDrop * scale;
        // A small shadow has less area to read by, so it keeps more strength.
        Color c = DefaultColor;
        c.a = Mathf.Lerp(0.22f, DefaultColor.a, Mathf.InverseLerp(0.3f, 1f, scale));
        shadow.color = c;
        shadow.Refresh();
        return shadow;
    }

    public void Refresh()
    {
        if (graphic != null)
            graphic.SetVerticesDirty();
    }

    public override void ModifyMesh(VertexHelper vh)
    {
        if (!IsActive() || vh.currentVertCount == 0 || blur <= 0.01f || color.a <= 0.001f)
            return;

        var rt = (RectTransform)transform;
        Rect rect = rt.rect;
        if (rect.width <= 0f || rect.height <= 0f)
            return;

        float radius = cornerRadius >= 0f
            ? cornerRadius
            : UIMotion.CornerRadius(graphic as Image, 12f);
        radius = Mathf.Min(radius, Mathf.Min(rect.width, rect.height) * 0.5f);

        // Sample the middle of the sprite: on the rounded panel sprite that
        // texel is solid white, so the vertex colour is what gets drawn.
        Vector4 uv = Vector2.one * 0.5f;
        if (graphic is Image image && image.sprite != null)
        {
            Vector4 outer = UnityEngine.Sprites.DataUtility.GetOuterUV(image.sprite);
            uv = new Vector2((outer.x + outer.z) * 0.5f, (outer.y + outer.w) * 0.5f);
        }

        Existing.Clear();
        vh.GetUIVertexStream(Existing);

        Output.Clear();
        BuildShadow(rect, radius, uv);
        Output.AddRange(Existing);

        vh.Clear();
        vh.AddUIVertexTriangleStream(Output);
    }

    void BuildShadow(Rect rect, float radius, Vector4 uv)
    {
        var centre = new Vector2(rect.center.x, rect.center.y - drop);
        float half = blur * 0.5f;

        var vertex = UIVertex.simpleVert;
        vertex.uv0 = uv;

        // The core: everything inside the innermost ring, at full strength.
        // It lies under the panel except for the strip the drop exposes.
        Ring(Inner, rect, centre, radius, -half);
        Color32 full = Tint(1f);
        for (int i = 0; i < RingSize; i++)
        {
            int next = (i + 1) % RingSize;
            Add(ref vertex, centre, full);
            Add(ref vertex, Inner[i], full);
            Add(ref vertex, Inner[next], full);
        }

        // The falloff: ring to ring, outwards.
        Color32 innerColor = full;
        for (int ring = 1; ring <= Rings; ring++)
        {
            float t = ring / (float)Rings;
            Ring(Outer, rect, centre, radius, Mathf.Lerp(-half, half, t));
            Color32 outerColor = Tint(1f - UIMotion.EaseInOut(t));

            for (int i = 0; i < RingSize; i++)
            {
                int next = (i + 1) % RingSize;
                Add(ref vertex, Inner[i], innerColor);
                Add(ref vertex, Outer[i], outerColor);
                Add(ref vertex, Outer[next], outerColor);

                Add(ref vertex, Inner[i], innerColor);
                Add(ref vertex, Outer[next], outerColor);
                Add(ref vertex, Inner[next], innerColor);
            }

            System.Array.Copy(Outer, Inner, RingSize);
            innerColor = outerColor;
        }
    }

    Color32 Tint(float strength)
    {
        Color c = color;
        c.a *= Mathf.Clamp01(strength);
        return c;
    }

    static void Add(ref UIVertex vertex, Vector2 position, Color32 tint)
    {
        vertex.position = position;
        vertex.color = tint;
        Output.Add(vertex);
    }

    /// <summary>The panel's rounded outline, grown by <paramref name="offset"/> (negative shrinks).</summary>
    static void Ring(Vector2[] points, Rect rect, Vector2 centre, float radius, float offset)
    {
        float halfW = Mathf.Max(0f, rect.width * 0.5f + offset);
        float halfH = Mathf.Max(0f, rect.height * 0.5f + offset);
        float r = Mathf.Clamp(radius + offset, 0f, Mathf.Min(halfW, halfH));

        int index = 0;
        for (int corner = 0; corner < 4; corner++)
        {
            float sx = corner == 0 || corner == 3 ? 1f : -1f;
            float sy = corner < 2 ? 1f : -1f;
            var arc = new Vector2(centre.x + sx * (halfW - r), centre.y + sy * (halfH - r));

            for (int s = 0; s <= Segments; s++)
            {
                float angle = (corner * 90f + s * 90f / Segments) * Mathf.Deg2Rad;
                points[index++] = arc + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r;
            }
        }
    }
}
