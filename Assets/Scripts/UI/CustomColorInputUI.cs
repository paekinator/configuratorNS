using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>A shared, explicit-apply RGB field for the design palette and individual colour groups.</summary>
public sealed class CustomColorInputUI : MonoBehaviour
{
    TMP_InputField _input;
    TextMeshProUGUI _text, _placeholder, _buttonText;
    Image _field, _preview, _button;

    public static TMP_InputField Create(RectTransform parent, string name, TMP_FontAsset font,
        float x, float y, float width, int current, Action<int> apply)
    {
        var go = new GameObject(name, typeof(RectTransform));
        go.transform.SetParent(parent, false);
        var rt = (RectTransform)go.transform;
        Place(rt, x, y, width, 30f);
        var ui = go.AddComponent<CustomColorInputUI>();
        ui.Build(rt, font, width, apply);
        SetCurrent(ui._input, current);
        return ui._input;
    }

    public static void SetCurrent(TMP_InputField input, int code)
    {
        if (input == null || input.isFocused) return;
        input.SetTextWithoutNotify(FinishStyle.IsCustomColorCode(code) ? FinishStyle.IdOf(code) : "");
        var owner = input.GetComponentInParent<CustomColorInputUI>();
        if (owner != null) owner.RefreshPreview();
    }

    void OnEnable()
    {
        UIThemeController.ThemeChanged += Restyle;
        Restyle();
    }
    void OnDisable() => UIThemeController.ThemeChanged -= Restyle;

    void Build(RectTransform parent, TMP_FontAsset font, float width, Action<int> apply)
    {
        var fieldGo = new GameObject("Hex", typeof(RectTransform), typeof(Image));
        fieldGo.transform.SetParent(parent, false);
        var fieldRt = (RectTransform)fieldGo.transform;
        Place(fieldRt, 0f, 0f, width - 82f, 30f);
        _field = fieldGo.GetComponent<Image>();

        var areaGo = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
        areaGo.transform.SetParent(fieldRt, false);
        var area = (RectTransform)areaGo.transform;
        area.anchorMin = Vector2.zero; area.anchorMax = Vector2.one;
        area.offsetMin = new Vector2(8f, 1f); area.offsetMax = new Vector2(-34f, -1f);
        _text = Text(area, "Text", "", font);
        _placeholder = Text(area, "Placeholder", "Custom #RRGGBB", font);

        _input = fieldGo.AddComponent<TMP_InputField>();
        _input.textViewport = area;
        _input.textComponent = _text;
        _input.placeholder = _placeholder;
        _input.lineType = TMP_InputField.LineType.SingleLine;
        _input.characterLimit = 7;
        _input.richText = false;
        _input.customCaretColor = true;
        if (font != null) _input.fontAsset = font;

        var previewGo = new GameObject("Preview", typeof(RectTransform), typeof(Image));
        previewGo.transform.SetParent(fieldRt, false);
        Place((RectTransform)previewGo.transform, width - 109f, -5f, 20f, 20f);
        _preview = previewGo.GetComponent<Image>();
        _preview.raycastTarget = false;

        var buttonGo = new GameObject("Apply", typeof(RectTransform), typeof(Image), typeof(Button));
        buttonGo.transform.SetParent(parent, false);
        Place((RectTransform)buttonGo.transform, width - 76f, 0f, 76f, 30f);
        _button = buttonGo.GetComponent<Image>();
        _buttonText = Text((RectTransform)buttonGo.transform, "Label", "Apply hex", font);
        _buttonText.alignment = TextAlignmentOptions.Midline;
        var button = buttonGo.GetComponent<Button>();
        button.targetGraphic = _button;
        UiPolish.HoverTint(button);

        void Commit()
        {
            if (!FinishStyle.TryCustomColorCode(_input.text, out int code))
            {
                SelectionStatus.Set("Enter six hex digits, for example #3A7BD5.", 4f);
                _input.Select();
                _input.ActivateInputField();
                return;
            }
            _input.SetTextWithoutNotify(FinishStyle.IdOf(code));
            apply(code);
        }
        button.onClick.AddListener(Commit);
        _input.onSubmit.AddListener(_ => { if (!_input.wasCanceled) Commit(); });
        _input.onValueChanged.AddListener(_ => RefreshPreview());

        // These three were sprite-less Images: hard-cornered boxes beside the
        // rounded swatches and buttons of the popovers they sit in.
        UiPolish.Round(_field, 8f);
        UiPolish.Round(_button, 8f);
        UiPolish.Round(_preview, 5f);
        Restyle();
    }

    void Restyle()
    {
        if (_field == null) return;
        _field.color = UIThemeController.SurfaceColor;
        _button.color = UIThemeController.SurfaceColor;
        _text.color = _buttonText.color = UIThemeController.InkColor;
        _placeholder.color = UIThemeController.MutedColor;
        _input.caretColor = UIThemeController.InkColor;
        Color accent = UIThemeController.AccentColor;
        _input.selectionColor = new Color(accent.r, accent.g, accent.b, 0.3f);
        RefreshPreview();
    }

    void RefreshPreview()
    {
        if (_preview == null) return;
        _preview.color = FinishStyle.TryCustomColorCode(_input.text, out int code) &&
            FinishStyle.TryFindByCode(code, out FinishStyle.Swatch swatch)
            ? swatch.Color : UIThemeController.MutedColor;
    }

    static TextMeshProUGUI Text(RectTransform parent, string name, string value, TMP_FontAsset font)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.transform.SetParent(parent, false);
        var text = go.GetComponent<TextMeshProUGUI>();
        text.rectTransform.anchorMin = Vector2.zero; text.rectTransform.anchorMax = Vector2.one;
        text.rectTransform.offsetMin = text.rectTransform.offsetMax = Vector2.zero;
        if (font != null) text.font = font;
        text.text = value; text.fontSize = 12f;
        text.alignment = TextAlignmentOptions.MidlineLeft;
        text.raycastTarget = false;
        text.richText = false;
        return text;
    }

    static void Place(RectTransform rt, float x, float y, float width, float height)
    {
        rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
        rt.pivot = new Vector2(0f, 1f);
        rt.anchoredPosition = new Vector2(x, y);
        rt.sizeDelta = new Vector2(width, height);
    }
}
