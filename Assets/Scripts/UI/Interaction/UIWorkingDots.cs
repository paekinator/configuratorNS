using UnityEngine;

/// <summary>
/// Three dots that rise and fall one after another: "something is being
/// worked on, and the app has not stopped".
///
/// A request to the designer takes anything up to a couple of minutes, and
/// for all of it the only sign of life was a button reading "Working…". A
/// still label looks the same whether the request is running or the app has
/// hung; movement is the only thing that tells the two apart.
///
/// Drawn with UIShape, so there is no sprite to ship. Unscaled time, like
/// the rest of the interface motion.
/// </summary>
public sealed class UIWorkingDots : MonoBehaviour
{
    const int Count = 3;
    const float Period = 1.15f;      // one full wave, in seconds
    const float Stagger = 0.16f;     // each dot this far behind the last

    readonly RectTransform[] _dots = new RectTransform[Count];
    readonly UIShape[] _shapes = new UIShape[Count];
    Color _color = Color.black;
    float _size = 7f;

    /// <summary>
    /// Build an indicator under <paramref name="parent"/>. The returned
    /// object is sized to its dots, pivoted at its left middle.
    /// </summary>
    public static UIWorkingDots Create(Transform parent, Color color, float dotSize = 7f)
    {
        var go = new GameObject("WorkingDots", typeof(RectTransform));
        go.layer = parent.gameObject.layer;
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        float gap = dotSize * 0.75f;
        rt.sizeDelta = new Vector2(Count * dotSize + (Count - 1) * gap, dotSize * 2.2f);
        rt.pivot = new Vector2(0f, 0.5f);

        var dots = go.AddComponent<UIWorkingDots>();
        dots._size = dotSize;
        dots._color = color;

        for (int i = 0; i < Count; i++)
        {
            UIShape shape = UIShape.Create(rt, "Dot" + i, dotSize * 0.5f, 0f, color);
            var dot = shape.rectTransform;
            dot.anchorMin = dot.anchorMax = new Vector2(0f, 0.5f);
            dot.pivot = new Vector2(0.5f, 0.5f);
            dot.sizeDelta = new Vector2(dotSize, dotSize);
            dot.anchoredPosition = new Vector2(dotSize * 0.5f + i * (dotSize + gap), 0f);
            dots._dots[i] = dot;
            dots._shapes[i] = shape;
        }

        dots.Apply(0f);
        return dots;
    }

    public void SetColor(Color color)
    {
        _color = color;
        Apply(Time.unscaledTime);
    }

    void OnEnable() => Apply(Time.unscaledTime);

    void Update() => Apply(Time.unscaledTime);

    void Apply(float time)
    {
        for (int i = 0; i < Count; i++)
        {
            if (_dots[i] == null)
                continue;

            // A short hop in the first part of the cycle, then rest.
            float phase = Mathf.Repeat(time - i * Stagger, Period) / Period;
            float hop = phase < 0.45f ? Mathf.Sin(phase / 0.45f * Mathf.PI) : 0f;

            Vector2 position = _dots[i].anchoredPosition;
            position.y = hop * _size * 0.55f;
            _dots[i].anchoredPosition = position;

            Color c = _color;
            c.a *= Mathf.Lerp(0.38f, 1f, hop);
            _shapes[i].color = c;
        }
    }
}
