using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The one modal in the app: a title, a sentence saying what is about to
/// happen, and two ways out.
///
/// Used where a two-click "Sure?" is not enough — deleting something that
/// holds other things. UIConfirmingButton is right for a single item, where
/// the cost of a mistake is one undo; it is not right for "this collection
/// holds 6 blocks", because the sentence explaining what you are about to
/// lose does not fit on a button.
///
/// Baked by ConfiguratorUIBuilder and shared. Nothing here builds UI, and
/// there is exactly one of these so two questions can never stack.
/// </summary>
public class UIConfirmDialog : MonoBehaviour
{
    [Header("Baked by ConfiguratorUIBuilder")]
    public GameObject backdrop;
    public GameObject card;
    public TextMeshProUGUI titleText;
    public TextMeshProUGUI messageText;
    public Button confirmButton;
    public Button cancelButton;
    public TextMeshProUGUI confirmLabel;

    Action _onConfirm;
    float _bakedConfirmWidth = -1f;
    float _bakedCancelX;

    void Awake()
    {
        if (confirmButton != null)
            confirmButton.onClick.AddListener(Confirm);
        if (cancelButton != null)
            cancelButton.onClick.AddListener(Cancel);
        FillCanvas(transform);
        Hide();
    }

    /// <summary>
    /// Stretch a modal's host over the whole canvas.
    ///
    /// The host is baked as a bare 100x100 rectangle at the centre, and the
    /// backdrop is stretched to its HOST — so the dimming layer was a
    /// 100-unit square hidden behind the card. Nothing was dimmed, and
    /// nothing behind the question was blocked: the dock, the rail and the
    /// scene all stayed clickable while it waited for an answer. The card is
    /// anchored to the host's centre, so it does not move.
    /// </summary>
    public static void FillCanvas(Transform host)
    {
        if (!(host is RectTransform rt))
            return;
        rt.anchorMin = Vector2.zero;
        rt.anchorMax = Vector2.one;
        rt.pivot = new Vector2(0.5f, 0.5f);
        rt.offsetMin = rt.offsetMax = Vector2.zero;
    }

    void Update()
    {
        if (card == null || !card.activeSelf)
            return;

        // Escape cancels. There is no keyboard shortcut for confirming: the
        // destructive answer should cost a deliberate click.
        if (Input.GetKeyDown(KeyCode.Escape))
            Cancel();
    }

    /// <summary>
    /// Ask, then run <paramref name="onConfirm"/> if the answer is yes.
    /// <paramref name="message"/> should say exactly what will be lost — a
    /// dialog that only says "are you sure?" has told the reader nothing they
    /// did not already know.
    /// </summary>
    public void Ask(string title, string message, string confirmText, Action onConfirm)
    {
        _onConfirm = onConfirm;

        if (titleText != null)
            titleText.text = title;
        if (messageText != null)
            messageText.text = message;
        if (confirmLabel != null)
            confirmLabel.text = confirmText;
        FitConfirmButton();

        // In front of everything, whenever it is asked. The host is baked as
        // the canvas's last child, but panels built at runtime are added
        // after it and would otherwise draw over the question.
        transform.SetAsLastSibling();

        if (backdrop != null)
        {
            backdrop.SetActive(true);
            backdrop.transform.SetAsLastSibling();
        }
        if (card != null)
        {
            card.SetActive(true);
            card.transform.SetAsLastSibling();
        }
    }

    /// <summary>
    /// Widen the confirm button to its label. It is baked 112 wide for
    /// "Delete"; "Delete collection" or "Discard and start" ran past both
    /// edges. It is pinned by its right edge, so it grows to the left and
    /// Cancel moves over by the same amount.
    /// </summary>
    void FitConfirmButton()
    {
        if (confirmButton == null || confirmLabel == null)
            return;

        var confirm = (RectTransform)confirmButton.transform;
        var cancel = cancelButton != null ? (RectTransform)cancelButton.transform : null;
        if (_bakedConfirmWidth < 0f)
        {
            _bakedConfirmWidth = confirm.sizeDelta.x;
            _bakedCancelX = cancel != null ? cancel.anchoredPosition.x : 0f;
        }

        float wanted = Mathf.Ceil(confirmLabel.GetPreferredValues(confirmLabel.text).x) + 36f;
        float width = Mathf.Max(_bakedConfirmWidth, wanted);
        confirm.sizeDelta = new Vector2(width, confirm.sizeDelta.y);
        if (cancel != null)
            cancel.anchoredPosition = new Vector2(_bakedCancelX - (width - _bakedConfirmWidth),
                                                  cancel.anchoredPosition.y);
    }

    void Confirm()
    {
        Action action = _onConfirm;
        Hide();
        // Cleared and the dialog closed BEFORE the action runs: the action
        // usually rebuilds the panel the dialog was asked from, and may ask
        // again.
        action?.Invoke();
    }

    public void Cancel() => Hide();

    void Hide()
    {
        _onConfirm = null;
        if (card != null)
            card.SetActive(false);
        if (backdrop != null)
            backdrop.SetActive(false);
    }
}
