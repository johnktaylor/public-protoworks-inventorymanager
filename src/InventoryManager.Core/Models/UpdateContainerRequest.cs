using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// Edits a container. A null <paramref name="ParentContainerId"/> keeps the
/// current parent; the main container can be edited but never moved.
/// <paramref name="ExpectedUpdatedAt"/> is an optional optimistic-concurrency
/// guard: when supplied, the write is rejected if the stored <c>UpdatedAt</c>
/// differs, so a read-modify-write over stale data cannot silently revert
/// another writer's edit.
/// </summary>
/// <remarks>
/// Container writes are name, type, parent, and field values only. Notes,
/// checklists, and attachments are ordinary child items and are edited through
/// the item requests or the attachment service.
/// </remarks>
public sealed record UpdateContainerRequest(
    Guid Id,
    string Name,
    Guid ContainerTypeId,
    Guid? ParentContainerId,
    IReadOnlyList<FieldValueInput> FieldValues,
    bool ConfirmTypeChange = false,
    DateTimeOffset? ExpectedUpdatedAt = null,
    VirtualGroupingMode? VirtualGroupingMode = null,
    ContainerItemSortField? ItemSortField = null,
    ContainerSortDirection? ItemSortDirection = null);
