using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// A rounded rectangle drawn as geometry: filled, or as an outline of a given
/// thickness. A circle is the same thing with the radius at half its size.
///
/// It exists for the small pieces the interaction layer draws on top of
/// existing controls — the focus ring on a text field, the dots of the
/// "working" indicator — where a sprite would be the wrong tool:
///
///  - a sliced sprite ties its corner radius to its border, so a ring that
///    has to hug fields of several radii would need a sprite per radius;
///  - it is deliberately NOT an Image. Several panels restyle themselves by
///    repainting every Image beneath them (SpacePlanningUI.Restyle does), and
///    a decoration that was an Image would be painted over as a card.
///
/// The edge is antialiased with a one-screen-pixel feather, so it stays crisp
/// at any canvas scale without needing MSAA on the overlay canvas.
/// </summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class UIShape : MaskableGraphic
{
    [SerializeField] float _radius = 10f;
    [SerializeField] float _stroke;

    /// <summary>Corner radius in canvas units. Clamped to half the rect.</summary>
    public float Radius
    {
        get => _radius;
        set
        {
            if (Mathf.Approximately(_radius, value)) return;
            _radius = value;
            SetVerticesDirty();
        }
    }

    /// <summary>Outline thickness in canvas units, measured inwards. Zero fills the shape.</summary>
    public float Stroke
    {
        get => _stroke;
        set
        {
            if (Mathf.Approximately(_stroke, value)) return;
            _stroke = value;
            SetVerticesDirty();
        }
    }

    const int Segments = 8;                      // per corner
    const int RingSize = 4 * (Segments + 1);

    /// <summary>Create a shape as a stretched, non-interactive child of <paramref name="parent"/>.</summary>
    public static UIShape Create(Transform parent, string name, float radius, float stroke, Color color)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.offsetMin = rt.offsetMax = Vector2.zero;

        var shape = go.AddComponent<UIShape>();
        shape._radius = radius;
        shape._stroke = stroke;
        shape.color = color;
        shape.raycastTarget = false;
        return shape;
    }

    protected override void OnPopulateMesh(VertexHelper vh)
    {
        vh.Clear();

        Rect rect = rectTransform.rect;
        if (rect.width <= 0f || rect.height <= 0f)
            return;

        float radius = Mathf.Clamp(_radius, 0f, Mathf.Min(rect.width, rect.height) * 0.5f);

        // One SCREEN pixel of feather, whatever the canvas scale is.
        float scale = canvas != null ? Mathf.Max(0.01f, canvas.scaleFactor) : 1f;
        float feather = 1f / scale;

        Color32 solid = color;
        Color32 clear = solid;
        clear.a = 0;

        // Outside in: the feathered edge, then the solid edge.
        int outerClear = AddRing(vh, rect, radius, feather * 0.5f, clear);
        int outerSolid = AddRing(vh, rect, radius, -feather * 0.5f, solid);
        Bridge(vh, outerClear, outerSolid);

        float limit = Mathf.Min(rect.width, rect.height) * 0.5f;
        if (_stroke > 0f && _stroke + feather < limit)
        {
            int innerSolid = AddRing(vh, rect, radius, -(_stroke - feather * 0.5f), solid);
            int innerClear = AddRing(vh, rect, radius, -(_stroke + feather * 0.5f), clear);
            Bridge(vh, outerSolid, innerSolid);
            Bridge(vh, innerSolid, innerClear);
            return;
        }

        // Filled: fan from the centre to the solid edge.
        int centre = vh.currentVertCount;
        vh.AddVert(rect.center, solid, Vector2.zero);
        for (int i = 0; i < RingSize; i++)
            vh.AddTriangle(centre, outerSolid + i, outerSolid + (i + 1) % RingSize);
    }

    /// <summary>
    /// One closed loop of vertices: the rounded rectangle grown by
    /// <paramref name="offset"/> (negative shrinks it). Every ring has the
    /// same number of points in the same order, so two rings can be joined
    /// point for point.
    /// </summary>
    static int AddRing(VertexHelper vh, Rect rect, float radius, float offset, Color32 color)
    {
        int start = vh.currentVertCount;

        float halfW = Mathf.Max(0f, rect.width * 0.5f + offset);
        float halfH = Mathf.Max(0f, rect.height * 0.5f + offset);
        float r = Mathf.Clamp(radius + offset, 0f, Mathf.Min(halfW, halfH));
        Vector2 c = rect.center;

        for (int corner = 0; corner < 4; corner++)
        {
            // 0 top-right, 1 top-left, 2 bottom-left, 3 bottom-right.
            float sx = corner == 0 || corner == 3 ? 1f : -1f;
            float sy = corner < 2 ? 1f : -1f;
            Vector2 centre = new Vector2(c.x + sx * (halfW - r), c.y + sy * (halfH - r));

            for (int s = 0; s <= Segments; s++)
            {
                float angle = (corner * 90f + s * 90f / Segments) * Mathf.Deg2Rad;
                Vector2 p = centre + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * r;
                vh.AddVert(p, color, Vector2.zero);
            }
        }

        return start;
    }

    static void Bridge(VertexHelper vh, int a, int b)
    {
        for (int i = 0; i < RingSize; i++)
        {
            int next = (i + 1) % RingSize;
            vh.AddTriangle(a + i, a + next, b + next);
            vh.AddTriangle(a + i, b + next, b + i);
        }
    }
}
