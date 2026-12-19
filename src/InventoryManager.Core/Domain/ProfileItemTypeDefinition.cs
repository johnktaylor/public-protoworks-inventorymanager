namespace InventoryManager.Core.Domain;

/// <summary>
/// An item type defined by one or more inventory profiles.
/// </summary>
public sealed record ProfileItemTypeDefinition(
    Guid Id,
    string Name,
    ItemKind Kind,
    int DisplayOrder,
    string? IconKey,
    bool IsBuiltIn,
    IReadOnlyList<BuiltInFieldDefinition> Fields,
    IReadOnlyList<string> ProfileKeys,
    IReadOnlyList<string>? Aliases = null);
