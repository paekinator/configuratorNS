using TMPro;
using UnityEngine;

/// <summary>
/// Keeps the price on the header button current, and makes it count.
///
/// WHY IT IS NOT IN BuildKitPanelUI. That component reads the estimate and
/// writes the header total — but the builder bakes it onto the Build Kit
/// PANEL, and the panel is baked switched off. A component on an inactive
/// object gets no Update, no LateUpdate and no OnEnable, so the "live total,
/// always on screen" was only ever written at the moment the panel was
/// opened. Build a whole bedroom and the header still read A$0; open and
/// close the panel and it froze at whatever it showed then.
///
/// So the header's refresh lives here, on the header button itself, which is
/// always on. The cadence is the one BuildKitPanelUI describes: the frame
/// after a build change (UIBuildStats recomputes in that frame's Update,
/// this reads in LateUpdate), and every quarter second besides, which is
/// how Space's own refresh reaches the header.
///
/// THE COUNT. The figure runs to a new total instead of switching to it. It
/// is the one number that answers every click in the scene, and a price that
/// visibly moves as a part goes down is noticed without being looked for.
/// In batch mode it does not count: the regressions read the label straight
/// after a change and must find the final figure.
/// </summary>
public sealed class BuildKitHeaderLive : MonoBehaviour
{
    public TextMeshProUGUI label;

    UIBuildStats _stats;
    float _shown = -1f;
    float _target;
    string _suffix = "";
    float _nextRead;
    int _readAtFrame = -1;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        var kit = FindFirstObjectByType<BuildKitPanelUI>(FindObjectsInactive.Include);
        if (kit == null || kit.headerTotal == null)
            return;

        // The label's parent is Btn_BuildKit, the button that is always shown.
        Transform host = kit.headerTotal.transform.parent != null
            ? kit.headerTotal.transform.parent
            : kit.headerTotal.transform;
        if (!host.TryGetComponent(out BuildKitHeaderLive live))
            live = host.gameObject.AddComponent<BuildKitHeaderLive>();

        live.label = kit.headerTotal;
        kit.header = live;
    }

    void OnEnable()
    {
        BuildHistory.Changed += MarkDirty;
        _readAtFrame = Time.frameCount + 1;
    }

    void OnDisable() => BuildHistory.Changed -= MarkDirty;

    void MarkDirty() => _readAtFrame = Time.frameCount + 1;

    void LateUpdate()
    {
        bool due = _readAtFrame >= 0 && Time.frameCount >= _readAtFrame;
        if (due || Time.unscaledTime >= _nextRead)
        {
            _readAtFrame = -1;
            _nextRead = Time.unscaledTime + 0.25f;
            Read();
        }

        Count();
    }

    /// <summary>Read the estimate now. The panel calls this when it opens or refreshes.</summary>
    public void Refresh()
    {
        Read();
        Count();
    }

    void Read()
    {
        if (_stats == null)
            _stats = FindFirstObjectByType<UIBuildStats>();
        if (_stats == null || label == null)
            return;

        _target = _stats.TotalPrice;
        string suffix = _stats.HasIncompletePricing ? "*" : "";

        // The first reading, a batch run, or only the "incomplete" mark
        // changing: nothing to count through, just the figure.
        bool snap = _shown < 0f || Application.isBatchMode;
        if (snap || suffix != _suffix)
        {
            _suffix = suffix;
            if (snap)
                _shown = _target;
            Write();
        }
    }

    void Count()
    {
        if (label == null || _shown < 0f || Mathf.Approximately(_shown, _target))
            return;

        _shown = UIMotion.Approach(_shown, _target, 9f, UIMotion.DeltaTime);
        if (Mathf.Abs(_shown - _target) < 0.5f)
            _shown = _target;
        Write();
    }

    void Write() => label.text = "A$" + _shown.ToString("N0") + _suffix;
}
