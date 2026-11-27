using UnityEngine;

/// <summary>
/// Optional production asset registration. Store in Resources/Decor/Definitions.
/// Keeping the prefab as a Resources path prevents eager loading of model art.
/// </summary>
[CreateAssetMenu(menuName = "NEOSPACE/Decor/Asset definition", fileName = "DecorAsset")]
public sealed class DecorAssetOverride : ScriptableObject
{
    public DecorAssetDefinition Definition = new DecorAssetDefinition();
    public Sprite Thumbnail;
}
