namespace InventoryManager.Server.Dtos;

internal sealed record CreateItemDto(
    string? Name,
    Guid ItemTypeId,
    Guid? ContainerId,
    double Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    IReadOnlyList<FieldValueDto>? FieldValues,
    string? NoteText,
    IReadOnlyList<ItemListEntryDto>? ListEntries);

internal sealed record UpdateItemDto(
    string? Name,
    Guid ItemTypeId,
    Guid ContainerId,
    double Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    IReadOnlyList<FieldValueDto>? FieldValues,
    bool? ConfirmTypeChange,
    DateTimeOffset? ExpectedUpdatedAt,
    string? NoteText,
    IReadOnlyList<ItemListEntryDto>? ListEntries);
