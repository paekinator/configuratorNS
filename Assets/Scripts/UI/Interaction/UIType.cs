using TMPro;
using UnityEngine;

/// <summary>
/// The interface's three text weights, for panels that are built in code.
///
/// The builder sets titles in DM Sans SemiBold, labels in Medium and running
/// text in Regular. A runtime panel has no access to those assets (the
/// builder loads them through the AssetDatabase), so each one borrows "a
/// font" from the first text it finds in the scene — which is a SemiBold
/// button label. That is why paragraphs in the runtime panels were set in the
/// weight meant for headings.
///
/// This finds all three weights the same way, by borrowing them from baked
/// text, so a runtime panel can set a paragraph as a paragraph. Each lookup
/// falls back to whatever the caller already had.
/// </summary>
public static class UIType
{
    const string Family = "DMSans";

    static Canvas _source;
    static TMP_FontAsset _regular, _medium, _semiBold;

    public static TMP_FontAsset Regular(Canvas canvas, TMP_FontAsset fallback)
    {
        Find(canvas);
        return _regular != null ? _regular : fallback;
    }

    public static TMP_FontAsset Medium(Canvas canvas, TMP_FontAsset fallback)
    {
        Find(canvas);
        return _medium != null ? _medium : fallback;
    }

    public static TMP_FontAsset SemiBold(Canvas canvas, TMP_FontAsset fallback)
    {
        Find(canvas);
        return _semiBold != null ? _semiBold : fallback;
    }

    static void Find(Canvas canvas)
    {
        if (canvas == null || canvas == _source)
            return;

        _source = canvas;
        _regular = _medium = _semiBold = null;

        foreach (TMP_Text text in canvas.GetComponentsInChildren<TMP_Text>(true))
        {
            TMP_FontAsset font = text.font;
            if (font == null)
                continue;

            string name = font.name;
            if (!name.StartsWith(Family))
                continue;

            if (_regular == null && name.Contains("Regular")) _regular = font;
            else if (_medium == null && name.Contains("Medium")) _medium = font;
            else if (_semiBold == null && name.Contains("SemiBold")) _semiBold = font;

            if (_regular != null && _medium != null && _semiBold != null)
                return;
        }
    }
}
