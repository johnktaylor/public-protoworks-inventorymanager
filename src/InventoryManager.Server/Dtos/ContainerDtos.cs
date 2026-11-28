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
    bool CanDelete);

internal sealed record CreateContainerDto(
    string? Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    IReadOnlyList<FieldValueDto>? FieldValues);

internal sealed record UpdateContainerDto(
    string? Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    IReadOnlyList<FieldValueDto>? FieldValues,
    bool? ConfirmTypeChange,
    DateTimeOffset? ExpectedUpdatedAt);

/// <summary>A configurable field value supplied by a caller.</summary>
internal sealed record FieldValueDto(
    Guid FieldDefinitionId,
    double? NumberValue,
    string? TextValue);

/// <summary>Body of the container and item move endpoints.</summary>
internal sealed record MoveNodeDto(Guid ContainerId);

/// <summary>Counts returned by a container delete.</summary>
internal sealed record DeleteContainerDto(
    int DeletedContainers,
    int DeletedItems,
    int ReparentedContainers,
    int ReparentedItems);

/// <summary>The id of a newly created node.</summary>
internal sealed record CreatedNodeDto(Guid Id);
