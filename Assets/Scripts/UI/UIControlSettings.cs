using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Drives the View card opened by the camera button: two camera schemes
/// (Walkthrough / Precise) with a legend of the active mappings, and the
/// Controls selector (Simple / Full / Engineering) that sets how much of
/// the software is shown — see WorkspaceProfile.
/// </summary>
public class UIControlSettings : MonoBehaviour
{
    public CameraControlManager manager;

    [Header("Panel")]
    public GameObject panel;

    [Header("Scheme buttons")]
    public Image walkthroughBg;
    public Image cadBg;
    public TMP_Text walkthroughLabel;
    public TMP_Text cadLabel;
    public TMP_Text legendText;

    [Header("Controls selector")]
    public Image simpleBg;
    public Image fullBg;
    public Image engineeringBg;
    public TMP_Text simpleLabel;
    public TMP_Text fullLabel;
    public TMP_Text engineeringLabel;
    public TMP_Text controlsNote;

    [Header("Display")]
    public TMP_Text fullscreenLabel;
    bool _shownFullscreen;

    [Header("Colors (legacy: selection colors now come from the theme)")]
    public Color activeBg = new Color(0.15f, 0.13f, 0.12f);
    public Color inactiveBg = new Color(0.95f, 0.94f, 0.91f);
    public Color activeText = Color.white;
    public Color inactiveText = new Color(0.15f, 0.13f, 0.12f);

    const string WalkthroughLegend =
        "W / A / S / D · move\n" +
        "Right-drag · look around\n" +
        "Q / E · up / down\n" +
        "Shift · sprint\n" +
        "Scroll · movement speed";

    const string CadLegend =
        "Right-drag · orbit\n" +
        "Shift + right-drag · pan\n" +
        "Middle-drag · pan\n" +
        "Ctrl + right-drag · zoom\n" +
        "Scroll · zoom to cursor\n" +
        "Double middle-click / F · zoom extents";

    const string SimpleNote = "Starts on quick tools. Single parts stay one click away on the Parts row.";
    const string FullNote = "Starts on the Parts row: every single part, plus quick tools.";
    const string EngineeringNote = "Full controls, the Precise camera, and the design code in the Build Kit for hand-off.";

    void OnEnable()
    {
        CameraControlManager.OnSchemeChanged += HandleSchemeChanged;
        UIThemeController.ThemeChanged += Refresh;
        WorkspaceProfile.Changed += Refresh;
        Refresh();
    }

    void OnDisable()
    {
        CameraControlManager.OnSchemeChanged -= HandleSchemeChanged;
        UIThemeController.ThemeChanged -= Refresh;
        WorkspaceProfile.Changed -= Refresh;
    }

    void Update()
    {
        // Fullscreen changes asynchronously; the browser's Escape action can
        // also change it without clicking this button.
        if (_shownFullscreen != Screen.fullScreen) RefreshFullscreen();
    }

    public void ToggleFullscreen()
    {
        // Keep the request directly in the click handler for browser user gestures.
        Screen.fullScreen = !Screen.fullScreen;
    }

    void RefreshFullscreen()
    {
        _shownFullscreen = Screen.fullScreen;
        if (fullscreenLabel != null)
            fullscreenLabel.text = _shownFullscreen ? "Exit fullscreen" : "Enter fullscreen";
    }

    public void TogglePanel()
    {
        if (panel != null)
        {
            panel.SetActive(!panel.activeSelf);
            if (panel.activeSelf)
            {
                // Only one rail panel at a time — they share the same slot.
                UIChrome.CloseOtherRailPanels(panel.transform.parent, panel.name);
                panel.transform.SetAsLastSibling();
                Refresh();
            }
        }
    }

    public void ClosePanel()
    {
        if (panel != null)
            panel.SetActive(false);
    }

    public void SelectWalkthrough()
    {
        if (manager != null)
            manager.SetWalkthrough();
    }

    public void SelectCad()
    {
        if (manager != null)
            manager.SetCad();
    }

    /// <summary>Simple keeps Furnish if that is what the person is doing; otherwise Customise.</summary>
    public void SelectSimple()
    {
        WorkspaceProfile.Set(WorkspaceProfile.Current == WorkspaceProfileKind.Furnish
            ? WorkspaceProfileKind.Furnish
            : WorkspaceProfileKind.Customise);
        Refresh();
    }

    public void SelectFull()
    {
        WorkspaceProfile.Set(WorkspaceProfileKind.Design);
        Refresh();
    }

    /// <summary>Engineering also switches the camera to Precise; the legend follows.</summary>
    public void SelectEngineering()
    {
        WorkspaceProfile.Set(WorkspaceProfileKind.Engineering);
        if (manager != null && manager.Scheme != CameraControlScheme.Cad)
            manager.SetCad();
        Refresh();
    }

    void HandleSchemeChanged(CameraControlScheme scheme) => Refresh();

    void Refresh()
    {
        RefreshFullscreen();
        if (manager == null)
            manager = FindFirstObjectByType<CameraControlManager>();

        bool cad = manager != null && manager.Scheme == CameraControlScheme.Cad;

        // Selection language shared with the tool cards: the chosen option
        // fills with the accent color. The old ink-on-card scheme was
        // unreadable in dark mode (the "selected" ink chip vanished into the
        // dark panel, so the light idle chip looked selected instead).
        Color selectedBg = UIThemeController.AccentColor;
        Color idleBg = UIThemeController.SurfaceColor;
        Color idleText = UIThemeController.InkColor;

        if (walkthroughBg != null) walkthroughBg.color = cad ? idleBg : selectedBg;
        if (cadBg != null) cadBg.color = cad ? selectedBg : idleBg;
        if (walkthroughLabel != null) walkthroughLabel.color = cad ? idleText : Color.white;
        if (cadLabel != null) cadLabel.color = cad ? Color.white : idleText;

        if (legendText != null)
        {
            legendText.text = cad ? CadLegend : WalkthroughLegend;
            legendText.color = UIThemeController.MutedColor;
        }

        string controls = WorkspaceProfile.ControlsLabel(WorkspaceProfile.Current);
        Paint(simpleBg, simpleLabel, controls == "Simple");
        Paint(fullBg, fullLabel, controls == "Full");
        Paint(engineeringBg, engineeringLabel, controls == "Engineering");
        if (controlsNote != null)
        {
            controlsNote.text = controls == "Simple" ? SimpleNote : controls == "Full" ? FullNote : EngineeringNote;
            controlsNote.color = UIThemeController.MutedColor;
        }

        // The card itself: runtime-injected panels are not registered with the
        // theme lists, so they'd stay a light card in dark mode. Style the
        // panel and its title directly from the theme tokens.
        if (panel != null && panel.TryGetComponent(out Image panelImg))
            panelImg.color = UIThemeController.CardColor;
        var title = panel != null ? panel.transform.Find("Title") : null;
        if (title != null && title.TryGetComponent(out TMP_Text titleText))
            titleText.color = UIThemeController.InkColor;

        void Paint(Image bg, TMP_Text label, bool on)
        {
            if (bg != null) bg.color = on ? selectedBg : idleBg;
            if (label != null) label.color = on ? Color.white : idleText;
        }
    }
}
