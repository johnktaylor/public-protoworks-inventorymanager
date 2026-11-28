using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.Server.Dtos;

/// <summary>One child of a container, as listed by the tree.</summary>
internal sealed record NodeSummaryDto(
    Guid Id,
    NodeKind Kind,
    string Name,
    Guid TypeId,
    string TypeName,
    int ChildCount,
    bool IsSystem,
    bool CanEdit,
    bool CanMove,
    bool CanDelete,
    double? Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    Guid? ParentContainerId,
    string? TypeIconKey,
    ItemKind? ItemKind);

/// <summary>A node's full details, including content metadata but never bytes.</summary>
internal sealed record NodeDetailsDto(
    Guid Id,
    NodeKind Kind,
    string Name,
    Guid TypeId,
    string TypeName,
    int ChildCount,
    bool IsSystem,
    bool CanEdit,
    bool CanMove,
    bool CanDelete,
    double? Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    Guid? ParentContainerId,
    string? TypeIconKey,
    ItemKind? ItemKind,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<FieldValueViewDto> FieldValues,
    string? NoteText,
    IReadOnlyList<ItemListEntryDto>? ListEntries,
    AttachmentDto? Attachment);

internal sealed record FieldValueViewDto(
    Guid FieldDefinitionId,
    string Name,
    FieldType FieldType,
    bool IsRequired,
    double? NumberValue,
    string? TextValue);

/// <summary>A checklist entry. <see cref="Id"/> is null when a caller supplies a new entry.</summary>
internal sealed record ItemListEntryDto(Guid? Id, string? Text, bool IsChecked);

/// <summary>Attachment metadata. The bytes are never exposed by the API.</summary>
internal sealed record AttachmentDto(
    string FileName,
    string? ContentType,
    long Length,
    string Sha256,
    DateTimeOffset CreatedAt);

/// <summary>One container on a path, Root excluded.</summary>
internal sealed record ContainerPathNodeDto(
    Guid Id,
    string Name,
    Guid TypeId,
    string TypeName,
    bool IsSystem);
