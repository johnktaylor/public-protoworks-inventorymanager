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
    bool CanDuplicate,
    double? Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    Guid? ParentContainerId,
    string? TypeIconKey,
    ItemKind? ItemKind,
    VirtualGroupingMode VirtualGroupingMode = VirtualGroupingMode.Inherit,
    ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit,
    int TotalItemCount = 0,
    double TotalItemQuantity = 0);

/// <summary>A transient virtual group of two or more identical ordinary items in one container.</summary>
internal sealed record VirtualItemGroupDto(
    string GroupKey,
    Guid ContainerId,
    string Name,
    Guid ItemTypeId,
    string TypeName,
    string? TypeIconKey,
    ItemKind ItemKind,
    double TotalQuantity,
    double MinimumQuantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    IReadOnlyList<FieldValueViewDto> FieldValues,
    IReadOnlyList<NodeSummaryDto> Members);

/// <summary>Body of <c>GET /api/containers/{id}/children-view</c>.</summary>
internal sealed record ContainerChildrenViewDto(
    Guid ContainerId,
    bool GlobalVirtualGroupingEnabled,
    VirtualGroupingMode ContainerVirtualGroupingMode,
    bool EffectiveVirtualGroupingEnabled,
    IReadOnlyList<NodeSummaryDto> Containers,
    IReadOnlyList<NodeSummaryDto> Items,
    IReadOnlyList<NodeSummaryDto> UngroupedItems,
    IReadOnlyList<VirtualItemGroupDto> VirtualGroups,
    ItemSortField GlobalItemSortField = ItemSortField.Name,
    SortDirection GlobalItemSortDirection = SortDirection.Ascending,
    ContainerItemSortField ContainerItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ContainerItemSortDirection = ContainerSortDirection.Inherit,
    ItemSortField EffectiveItemSortField = ItemSortField.Name,
    SortDirection EffectiveItemSortDirection = SortDirection.Ascending,
    int TotalItemCount = 0,
    double TotalItemQuantity = 0);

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
    bool CanDuplicate,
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
    AttachmentDto? Attachment,
    VirtualGroupingMode VirtualGroupingMode = VirtualGroupingMode.Inherit,
    ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit,
    int TotalItemCount = 0,
    double TotalItemQuantity = 0);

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
