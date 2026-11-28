using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>A configurable field value together with the definition it belongs to.</summary>
public sealed record FieldValueView(
    Guid FieldDefinitionId,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    double? NumberValue,
    string? TextValue);
