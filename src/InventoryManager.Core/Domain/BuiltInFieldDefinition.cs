namespace InventoryManager.Core.Domain;

/// <summary>A configurable field seeded with a built-in type.</summary>
public sealed record BuiltInFieldDefinition(
    Guid Id,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText);
