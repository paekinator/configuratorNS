using UnityEngine;

/// <summary>
/// Identity of one generated finish part (veneer, cap, foot): the frame it
/// dresses and its address on that frame. Finish objects are otherwise
/// anonymous dressing that is regenerated wholesale, so this is what lets a
/// click on a veneer find the colour entry it belongs to, and lets the
/// colour survive the next regeneration (the entry lives on the frame root,
/// see <see cref="PartColorTag"/>).
/// </summary>
public sealed class FinishPartRef : MonoBehaviour
{
    public Transform Host;
    public DressingKey Key;
    public string Model;

    /// <summary>The part's stored colour choice (exact entry, else the frame's whole-frame entry).</summary>
    public PartColor Color => PartColorTag.DressingColorOf(Host, Key);

    /// <summary>Swatch code actually worn (0 = the palette's dressing swatch).</summary>
    public int ResolvedSwatch => PartColorGroups.Resolve(Color);

    /// <summary>Feet stay black in the physical system; everything else takes colour.</summary>
    public bool Colourable => Key.Kind != (byte)DressingKind.Foot;

    public bool Matches(Transform host, in DressingKey key) => Host == host && Key.Equals(key);
}
