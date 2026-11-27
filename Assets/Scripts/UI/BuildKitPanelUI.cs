using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The Build Kit: the live total in the header, and the panel behind it.
///
/// A BUTTON, not a dock tab. The price and the parts list are an outcome
/// you check while you work, not a tray you work from, and every good
/// configurator pins that outcome where the eye returns: top right, always
/// visible, one click to expand. The dock briefly had a Checkout tab for
/// this; it was never built, so the total simply disappeared from view, and
/// the word promised a purchase the app cannot make.
///
/// "Build Kit" is the platform's own name for the physical component offer
/// a configuration turns into. The panel holds what belongs to it: the
/// estimate, the parts count, the fit against your space, and the three
/// actions that used to be 8.5pt text rows on the rail — the parts list,
/// the quote request and the space brief. WorkflowReviewUI wires those.
///
/// The number comes from UIBuildStats, which recomputes the estimate as the
/// structure changes in both workspaces; this only reads it. It reads on
/// the frame AFTER a build change (UIBuildStats refreshes on the next frame's
/// Update, this in LateUpdate) and every quarter second besides, which is
/// how Space mode's own refresh cadence reaches the header.
/// </summary>
public class BuildKitPanelUI : MonoBehaviour
{
    [Header("Baked by ConfiguratorUIBuilder")]
    public GameObject panel;

    [Tooltip("The total on the header button, visible at all times.")]
    public TextMeshProUGUI headerTotal;

    public TextMeshProUGUI totalText;
    public TextMeshProUGUI partsText;
    public TextMeshProUGUI fitText;

    [Tooltip("The design-code button; shown only in the Engineering profile.")]
    public GameObject technicalButton;

    UIBuildStats _stats;
    BuildController _build;
    float _nextRefresh;
    int _refreshAtFrame = -1;

    void OnEnable()
    {
        BuildHistory.Changed += MarkDirty;
        _refreshAtFrame = Time.frameCount + 1;
    }

    void OnDisable() => BuildHistory.Changed -= MarkDirty;

    void MarkDirty() => _refreshAtFrame = Time.frameCount + 1;

    /// <summary>Wired to the header button by the builder.</summary>
    public void TogglePanel()
    {
        if (panel == null)
            return;

        if (panel.activeSelf)
        {
            ClosePanel();
            return;
        }

        // Only one of the rail-side panels at a time — they share the slot.
        UIChrome.CloseOtherRailPanels(panel.transform.parent, panel.name);
        panel.SetActive(true);
        panel.transform.SetAsLastSibling();
        RefreshNow();
    }

    public void ClosePanel()
    {
        if (panel != null)
            panel.SetActive(false);
    }

    void Update()
    {
        if (panel != null && panel.activeSelf && Input.GetKeyDown(KeyCode.Escape))
            ClosePanel();
    }

    /// <summary>
    /// The header total's own driver, on the header button. Set by
    /// BuildKitHeaderLive when it attaches; see there for why the header
    /// cannot be kept live from this component.
    /// </summary>
    [System.NonSerialized] public BuildKitHeaderLive header;

    void LateUpdate()
    {
        bool due = _refreshAtFrame >= 0 && Time.frameCount >= _refreshAtFrame;
        if (!due && Time.unscaledTime < _nextRefresh)
            return;
        _refreshAtFrame = -1;
        _nextRefresh = Time.unscaledTime + 0.25f;
        RefreshNow();
    }

    void RefreshNow()
    {
        if (_stats == null)
            _stats = FindFirstObjectByType<UIBuildStats>();
        if (_stats == null)
            return;

        string total = "A$" + _stats.TotalPrice.ToString("N0") + (_stats.HasIncompletePricing ? "*" : "");
        // The header has its own driver once the scene is running; it is
        // told to read now so the panel and the button never disagree.
        if (header != null)
            header.Refresh();
        else if (headerTotal != null)
            headerTotal.text = total;

        if (panel == null || !panel.activeSelf)
            return;

        if (technicalButton != null && technicalButton.activeSelf != WorkspaceProfile.IsEngineering)
            technicalButton.SetActive(WorkspaceProfile.IsEngineering);

        if (totalText != null)
            totalText.text = total;

        if (partsText != null)
        {
            int n = _stats.PartCount;
            string parts = n == 0 ? "Nothing placed yet" : n == 1 ? "1 part" : n + " parts";
            if (n > 0)
                parts += " · estimate";
            if (_stats.HasIncompletePricing)
                parts += $" · {_stats.UnpricedPartCount} unpriced";
            partsText.text = parts;
        }

        if (fitText != null)
            fitText.text = FitLine();
    }

    /// <summary>
    /// The space brief and whether the build fits it, or the invitation to
    /// set one. Same arithmetic as the size dialog's own readout.
    /// </summary>
    string FitLine()
    {
        if (!SpacePlanningUI.TryGetTarget(out SpacePlanningTarget target))
            return "No space set yet · Your space checks the fit as you build";

        string brief = $"Your space {target.WidthMm} × {target.DepthMm} × {target.HeightMm} mm";
        if (_build == null)
            _build = FindFirstObjectByType<BuildController>();
        if (_build == null || !StructureBounds.TryCompute(_build, out var bounds))
            return brief;

        bool fits = target.Fits(bounds.WidthMm, bounds.DepthMm, bounds.HeightMm);
        return brief + (fits ? " · fits" : " · the build exceeds it");
    }
}
