using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// A field definition as the type editor sees it. <paramref name="HasValues"/>
/// tells the editor whether the field type may still change.
/// </summary>
public sealed record FieldDefinitionDetails(
    Guid Id,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText,
    bool HasValues);
