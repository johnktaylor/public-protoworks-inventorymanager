using InventoryManager.Core.Domain;

namespace InventoryManager.Server.Dtos;

/// <summary>A container in the flat parent-picker list, with its display path.</summary>
internal sealed record ContainerChoiceDto(
    Guid Id,
    string Name,
    Guid? ParentContainerId,
    string TypeName,
    bool IsSystem,
    string Path,
    int Depth,
    bool CanEdit,
    bool CanMove,
    bool CanDelete,
    bool CanDuplicate,
    VirtualGroupingMode VirtualGroupingMode = VirtualGroupingMode.Inherit,
    ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit);

internal sealed record CreateContainerDto(
    string? Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    IReadOnlyList<FieldValueDto>? FieldValues,
    VirtualGroupingMode? VirtualGroupingMode = null,
    ContainerItemSortField? ItemSortField = null,
    ContainerSortDirection? ItemSortDirection = null);

internal sealed record UpdateContainerDto(
    string? Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    IReadOnlyList<FieldValueDto>? FieldValues,
    bool? ConfirmTypeChange,
    DateTimeOffset? ExpectedUpdatedAt,
    VirtualGroupingMode? VirtualGroupingMode = null,
    ContainerItemSortField? ItemSortField = null,
    ContainerSortDirection? ItemSortDirection = null);

/// <summary>Body of <c>PUT /api/containers/{id}/virtual-grouping</c>.</summary>
internal sealed record UpdateContainerVirtualGroupingRequest(VirtualGroupingMode? Mode);

/// <summary>Body of <c>PUT /api/containers/{id}/item-sort</c>.</summary>
internal sealed record UpdateContainerItemSortRequest(
    ContainerItemSortField? Field,
    ContainerSortDirection? Direction);

/// <summary>Body of <c>POST /api/containers/{id}/virtual-groups/move</c>.</summary>
internal sealed record MoveVirtualGroupDto(string? GroupKey, Guid ContainerId);

/// <summary>Response body of <c>POST /api/containers/{id}/virtual-groups/move</c>.</summary>
internal sealed record MoveVirtualGroupResultDto(
    int MovedItems,
    Guid? FirstMovedItemId,
    string? DestinationGroupKey);

/// <summary>A configurable field value supplied by a caller.</summary>
internal sealed record FieldValueDto(
    Guid FieldDefinitionId,
    double? NumberValue,
    string? TextValue);

/// <summary>Body of the container and item move endpoints.</summary>
internal sealed record MoveNodeDto(Guid ContainerId);

/// <summary>Optional body of the container and item duplicate endpoints.</summary>
internal sealed record DuplicateNodeDto(string? Name);

/// <summary>Counts returned by a container delete.</summary>
internal sealed record DeleteContainerDto(
    int DeletedContainers,
    int DeletedItems,
    int ReparentedContainers,
    int ReparentedItems);

/// <summary>The id of a newly created node.</summary>
internal sealed record CreatedNodeDto(Guid Id);
