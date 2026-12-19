namespace InventoryManager.Core.Domain;

/// <summary>
/// A container type defined by one or more inventory profiles.
/// </summary>
public sealed record ProfileContainerTypeDefinition(
    Guid Id,
    string Name,
    int DisplayOrder,
    string? IconKey,
    bool IsBuiltIn,
    IReadOnlyList<BuiltInFieldDefinition> Fields,
    IReadOnlyList<string> ProfileKeys,
    IReadOnlyList<string>? Aliases = null);
