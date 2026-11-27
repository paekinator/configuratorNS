using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shared styling for panels that are built in code at runtime, so they get
/// the exact same finish as the editor-baked ones:
///
///  - <see cref="SoftShadow"/> gives a panel the soft drop shadow every card
///    in the app carries (see <see cref="UISoftShadow"/> for why it is drawn
///    in the panel's own mesh rather than as a child image).
///  - <see cref="HoverTint"/> applies one consistent hover/pressed tint.
/// </summary>
public static class UiPolish
{
    /// <summary>
    /// Attach the soft drop shadow used by every panel. <paramref name="scale"/>
    /// shrinks it for small surfaces: a pill wants about a third.
    ///
    /// This used to add a "Shadow" child holding the Evo shadow sprite. A
    /// child draws over its parent's fill, and the stretched sprite's soft
    /// edge reached well inside the card, so every runtime card wore a grey
    /// band round its inside edge. The panel now casts the shadow itself,
    /// behind its own fill, and nothing is added to the hierarchy.
    /// </summary>
    public static void SoftShadow(RectTransform panel, float scale = 1f)
    {
        if (panel == null)
            return;

        if (UISoftShadow.Attach(panel.gameObject, scale) != null)
            return;

        // No graphic to carry a mesh shadow: keep the old plain fallback.
        var fallback = panel.gameObject.AddComponent<Shadow>();
        fallback.effectColor = new Color(0f, 0f, 0f, 0.18f);
        fallback.effectDistance = new Vector2(0f, -2f);
    }

    static Sprite _rounded;
    static float _roundedCorner;

    /// <summary>
    /// Give <paramref name="image"/> the house rounded corner, at
    /// <paramref name="radius"/> canvas units. An Image with no sprite draws
    /// as a hard-edged rectangle, which is what the hex fields, the guide and
    /// the quote window were — square boxes in an interface where everything
    /// else is rounded.
    ///
    /// The sprite is borrowed from PartsPanel, the same donor every runtime
    /// panel already copies its card from. False when it cannot be found.
    /// </summary>
    public static bool Round(Image image, float radius)
    {
        if (image == null)
            return false;

        if (_rounded == null)
        {
            Canvas canvas = image.canvas != null ? image.canvas.rootCanvas : Object.FindFirstObjectByType<Canvas>();
            Transform donor = canvas != null ? UIChrome.FindPanel(canvas.transform, "PartsPanel") : null;
            Image source = donor != null ? donor.GetComponent<Image>() : null;
            if (source == null || source.sprite == null)
                return false;

            _rounded = source.sprite;
            // A sliced corner is the sprite's border in canvas units, divided
            // by the multiplier; 50 for the builder's rounded sprite.
            _roundedCorner = _rounded.border.x * canvas.referencePixelsPerUnit
                             / Mathf.Max(0.01f, _rounded.pixelsPerUnit);
        }

        image.sprite = _rounded;
        image.type = Image.Type.Sliced;
        image.pixelsPerUnitMultiplier = _roundedCorner / Mathf.Max(1f, radius);
        return true;
    }

    /// <summary>
    /// One hover/pressed tint for every code-built button. These are the
    /// starting values; UIPressFeedback retunes them per button (darker on
    /// light fills, lifted on dark ones) as soon as the button is on screen.
    /// </summary>
    public static void HoverTint(Button button)
    {
        var colors = button.colors;
        colors.normalColor = Color.white;
        colors.highlightedColor = new Color(0.925f, 0.925f, 0.925f, 1f);
        colors.pressedColor = new Color(0.84f, 0.84f, 0.84f, 1f);
        colors.selectedColor = Color.white;
        colors.fadeDuration = UIMotion.Quick;
        button.colors = colors;
    }
}
