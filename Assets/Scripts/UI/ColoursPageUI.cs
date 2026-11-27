using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The Space workspace's Colours tab: one card that opens the colour groups
/// panel (<see cref="PartColorPopover"/>). In Space a placed design's
/// structure and palette are sealed; what its maker left adjustable are its
/// colour groups, stored in the design's code. The panel's Space branch
/// lists the groups of the selected design and recolours one through
/// SpaceInteractionController.RecolourGroup: the selected copies are
/// re-issued with the swatch written into their code, one Space history
/// step. The tab used to open the Design palette popover, which had nothing
/// to govern here. The card's caption is baked by ConfiguratorUIBuilder.
/// </summary>
public class ColoursPageUI : MonoBehaviour
{
    [Header("Baked by ConfiguratorUIBuilder")]
    public Button coloursCard;

    void Awake()
    {
        if (coloursCard != null)
            coloursCard.onClick.AddListener(Open);
    }

    static void Open()
    {
        ActiveInteraction.Exit();
        PartColorPopover.Open();
    }
}
