using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>Text input owns keyboard navigation even after the pointer leaves its rectangle.</summary>
public static class UIKeyboardFocus
{
    public static bool IsTyping
    {
        get
        {
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            return selected != null && selected.activeInHierarchy &&
                (selected.GetComponentInParent<TMP_InputField>() != null ||
                 selected.GetComponentInParent<InputField>() != null);
        }
    }
}
