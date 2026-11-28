namespace InventoryManager.Core.Domain;

/// <summary>
/// A validated inventory profile loaded from a profile folder's JSON configuration
/// and optional monochrome icon definitions.
/// </summary>
public sealed record InventoryProfileDefinition(
    string Key,
    string Name,
    string Description,
    int DisplayOrder,
    bool IsBuiltIn,
    IReadOnlyList<ProfileItemTypeDefinition> ItemTypes,
    IReadOnlyList<ProfileContainerTypeDefinition> ContainerTypes)
{
    public IReadOnlyList<ProfileIconDefinition> Icons { get; init; } = [];
}
