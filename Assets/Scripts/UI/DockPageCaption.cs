using UnityEngine;

/// <summary>
/// The standing description of the dock page that is open, read by the
/// status pill.
///
/// This line has moved twice. It sat in the dock's left column under a
/// "Tools"/"Parts" heading; then in a footer along the bottom of the dock,
/// once the column held the Tools/Parts list itself. The footer went with
/// the slim dock (September 2026): 36 units of height for one line of grey
/// text, on a screen where the dock already hid a third of the build. The
/// caption now goes where every other "what is this / what do I do now"
/// line already goes — the status pill above the dock — and only for pages
/// that have nothing better to say for themselves. On the Build page the
/// pill's own guidance (the armed tool, the next click) is richer, so this
/// stays quiet there and lets UIStatusBar speak.
///
/// It is deliberately NOT the live step guidance and never outranks it:
/// UIStatusBar consults this after SelectionStatus, so a selection count, a
/// placement error or Space mode's own idle line still win.
/// </summary>
public class DockPageCaption : MonoBehaviour
{
    /// <summary>The live instance, for <see cref="TryGet"/>. One per scene.</summary>
    public static DockPageCaption Instance { get; private set; }

    [Tooltip("Assigned by the builder; found at runtime if it is missing.")]
    public DockTabs dockTabs;

    /// <summary>
    /// The Design workspace's Designs tab can save a design as well as place
    /// one, so it says so. The Space workspace's can only place.
    /// </summary>
    public string designsCaption = "Click a design to place it, or save part of your scene as a design";
    public string spaceDesignsCaption = "Pick a design to add it to your space";
    public string coloursCaption = "Colour groups of the selected design · opens the colour groups";
    public string decorCaption = "Drag decor into your scene · click to preview · Escape to cancel";
    public string spaceDecorCaption = "Decor comes with each placed design · Decor on / off hides it · edit decor in Design";

    void OnEnable()
    {
        Instance = this;
        if (dockTabs == null)
            dockTabs = GetComponent<DockTabs>();
        if (dockTabs == null)
            dockTabs = FindFirstObjectByType<DockTabs>();
    }

    void OnDisable()
    {
        if (Instance == this)
            Instance = null;
    }

    /// <summary>
    /// The caption of the open page, when that page is not Build. False on
    /// the Build page, where UIStatusBar's own guidance is the better line,
    /// and in a scene without a dock.
    /// </summary>
    public static bool TryGet(out string caption)
    {
        caption = null;
        DockPageCaption owner = Instance;
        return owner != null && owner.Describe(out caption);
    }

    public bool Describe(out string caption)
    {
        caption = null;
        if (dockTabs == null)
            return false;

        switch (dockTabs.CurrentPage)
        {
            case DockTabs.Page.Designs:
            case DockTabs.Page.SpaceDesigns:
                caption = dockTabs.CurrentMode == DockTabs.Mode.Space
                    ? spaceDesignsCaption
                    : designsCaption;
                return true;

            case DockTabs.Page.Colours:
                caption = coloursCaption;
                return true;

            case DockTabs.Page.Decor:
                caption = dockTabs.CurrentMode == DockTabs.Mode.Space
                    ? spaceDecorCaption
                    : decorCaption;
                return true;

            default:
                return false;
        }
    }
}
