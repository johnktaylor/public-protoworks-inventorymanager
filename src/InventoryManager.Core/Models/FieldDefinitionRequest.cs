using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// A field definition in a type-editor save. A null <paramref name="Id"/>
/// creates a new field; an existing id renames or reorders it.
/// </summary>
public sealed record FieldDefinitionRequest(
    Guid? Id,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    int DisplayOrder,
    string? HelpText);
