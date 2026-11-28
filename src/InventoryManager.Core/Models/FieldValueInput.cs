namespace InventoryManager.Core.Models;

/// <summary>
/// A value supplied by the caller for one configurable field. The service
/// validates the shape against the field definition and the owner's type.
/// </summary>
public sealed record FieldValueInput(Guid FieldDefinitionId, double? NumberValue, string? TextValue);
