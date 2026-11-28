namespace InventoryManager.Core.Domain;

/// <summary>A seeded container type. Built-in types cannot be deleted.</summary>
public sealed record BuiltInContainerType(
    Guid Id,
    string Name,
    int DisplayOrder,
    IReadOnlyList<BuiltInFieldDefinition> Fields);
