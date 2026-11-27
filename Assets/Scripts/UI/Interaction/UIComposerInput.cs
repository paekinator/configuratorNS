using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

/// <summary>
/// A multi-line text box that behaves like a message composer:
///
///     Enter           sends (raises onSubmit) and KEEPS the keyboard
///     Shift + Enter   starts a new line
///     Tab             is not typed into the text
///
/// TMP_InputField offers two multi-line modes and neither is this one.
/// MultiLineSubmit sends on Enter but also on Shift+Enter, and drops focus
/// as it does, so the next message needs a click first. MultiLineNewline
/// keeps focus but Enter only ever adds a line — which is why the designer
/// prompt needed Ctrl+Enter, a shortcut nobody guesses.
///
/// This stays in MultiLineNewline and intercepts the one character that
/// matters. TMP turns Enter into '\n' and Shift+Enter into a vertical tab
/// before appending, so the two arrive here already told apart.
///
/// Pasted text goes through Append(string), not through the key path, so a
/// paste containing line breaks is inserted whole rather than sent at its
/// first newline.
///
/// IME. Enter also COMMITS a composition (the last Hangul syllable, a kana
/// conversion). That Enter belongs to the input method, not to the message,
/// so an Enter that arrives while a composition is open — or on the frame
/// after one closed — is swallowed instead of sending half a sentence.
/// </summary>
public sealed class UIComposerInput : TMP_InputField
{
    bool _sendRequested;
    bool _pasting;
    int _compositionFrame = -10;

    /// <summary>
    /// Build a composer on <paramref name="host"/>. The settings that make it
    /// one are applied here so every composer behaves the same.
    /// </summary>
    public static UIComposerInput Create(GameObject host)
    {
        var input = host.AddComponent<UIComposerInput>();
        input.lineType = LineType.MultiLineNewline;
        input.richText = false;
        // Clicking back into a half-written message must not select all of
        // it: the next key would replace the lot.
        input.onFocusSelectAll = false;
        // Escape closes the panel the composer lives in. It must not also
        // throw away what was typed.
        input.restoreOriginalTextOnEscape = false;
        // Keep the caret and selection where they were when focus comes back.
        input.resetOnDeActivation = false;
        return input;
    }

    protected override bool IsValidChar(char c)
    {
        // The vertical tab is Shift+Enter; the base class drops it as a
        // control character, which is why Shift+Enter did nothing at all.
        return c == '\v' || base.IsValidChar(c);
    }

    protected override void Append(string input)
    {
        _pasting = true;
        try { base.Append(input); }
        finally { _pasting = false; }
    }

    protected override void Append(char input)
    {
        if (_pasting)
        {
            base.Append(input);
            return;
        }

        switch (input)
        {
            case '\t':
                return;

            case '\v':
                base.Append('\n');
                return;

            case '\n':
                bool composing = Composing || Time.frameCount - _compositionFrame <= 1;
                if (!composing)
                    _sendRequested = true;
                return;
        }

        base.Append(input);
    }

    /// <summary>
    /// Whether an input-method composition is open. The base class keeps its
    /// own copy of this private, so it is read from the same place it reads.
    /// </summary>
    static bool Composing
    {
        get
        {
            EventSystem events = EventSystem.current;
            string composition = events != null && events.currentInputModule != null &&
                                 events.currentInputModule.input != null
                ? events.currentInputModule.input.compositionString
                : Input.compositionString;
            return !string.IsNullOrEmpty(composition);
        }
    }

    /// <summary>
    /// The event system's own "Submit" (also bound to Enter) reaches the
    /// selected object as well as the key itself. The base class answers it
    /// by submitting and dropping focus — whatever modifier is held, so
    /// Shift+Enter would send. Here the KEY decides what Enter means, so the
    /// navigation event only wakes a composer that is selected but idle.
    /// </summary>
    public override void OnSubmit(BaseEventData eventData)
    {
        if (!isFocused)
            ActivateInputField();
        eventData?.Use();
    }

    protected override void LateUpdate()
    {
        if (Composing)
            _compositionFrame = Time.frameCount;

        base.LateUpdate();

        if (!_sendRequested)
            return;
        _sendRequested = false;
        SendOnSubmit();
    }
}
