namespace InventoryManager.Core.Domain;

/// <summary>A seeded item type. Built-in types cannot be deleted.</summary>
public sealed record BuiltInItemType(
    Guid Id,
    string Name,
    ItemKind Kind,
    int DisplayOrder,
    IReadOnlyList<BuiltInFieldDefinition> Fields);
