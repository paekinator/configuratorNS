using UnityEngine;

/// <summary>
/// One set of timings and curves for interface motion, so a button, a panel
/// and a chat bubble all move like parts of the same product.
///
/// Everything here runs on UNSCALED time. The configurator is a tool: if
/// anything ever pauses or slows the game clock, the interface must still
/// answer the pointer (the same rule UIHoverReveal and DockCollapse follow).
///
/// Durations are deliberately short. Motion in a tool is there to say where
/// something came from and that a press was felt, never to be watched.
/// </summary>
public static class UIMotion
{
    /// <summary>Hover and press feedback.</summary>
    public const float Quick = 0.10f;

    /// <summary>A panel, popover or dialog arriving.</summary>
    public const float Standard = 0.18f;

    /// <summary>A panel leaving. Shorter than arriving: the person has already moved on.</summary>
    public const float Exit = 0.11f;

    /// <summary>
    /// Frame time for interface motion. Clamped, so a hitch (a domain reload,
    /// a large import) does not make an animation jump to its end.
    /// </summary>
    public static float DeltaTime => Mathf.Min(Time.unscaledDeltaTime, 0.05f);

    /// <summary>Fast start, gentle landing. The default for anything arriving.</summary>
    public static float EaseOut(float t)
    {
        float u = 1f - Mathf.Clamp01(t);
        return 1f - u * u * u;
    }

    /// <summary>Gentle at both ends, for something that travels between two rests.</summary>
    public static float EaseInOut(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }

    /// <summary>
    /// Move <paramref name="current"/> towards <paramref name="target"/> at an
    /// exponential rate, independent of frame rate. A rate of 30 closes about
    /// 95% of the gap in a tenth of a second.
    /// </summary>
    public static float Approach(float current, float target, float rate, float deltaTime)
    {
        return Mathf.Lerp(current, target, 1f - Mathf.Exp(-rate * deltaTime));
    }

    /// <summary>
    /// Perceived lightness of a colour, 0 to 1. Used to pick whether feedback
    /// on a surface should darken it (light surfaces) or lift it (dark ones).
    /// </summary>
    public static float Luminance(Color c)
    {
        return 0.2126f * c.r + 0.7152f * c.g + 0.0722f * c.b;
    }

    /// <summary>
    /// The corner radius, in canvas units, that a sliced Image is drawn with.
    /// The builder's panels all use one rounded sprite and set the radius
    /// through pixelsPerUnitMultiplier, so anything drawn AROUND a panel (a
    /// shadow, a focus ring) can match its corner by asking the panel.
    /// Returns <paramref name="fallback"/> for an Image that is not sliced.
    /// </summary>
    public static float CornerRadius(UnityEngine.UI.Image image, float fallback)
    {
        if (image == null || image.sprite == null || image.type != UnityEngine.UI.Image.Type.Sliced)
            return fallback;

        float border = image.sprite.border.x;
        if (border <= 0f)
            return fallback;

        Canvas canvas = image.canvas;
        float reference = canvas != null ? canvas.referencePixelsPerUnit : 100f;
        float unitsPerPixel = reference / Mathf.Max(0.01f, image.sprite.pixelsPerUnit);
        float radius = border * unitsPerPixel / Mathf.Max(0.01f, image.pixelsPerUnitMultiplier);

        Rect rect = image.rectTransform.rect;
        return Mathf.Min(radius, Mathf.Min(rect.width, rect.height) * 0.5f);
    }
}
