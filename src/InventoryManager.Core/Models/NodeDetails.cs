using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// Everything the details/editor pane needs for one node. Item-only properties
/// are null for containers and vice versa.
/// </summary>
/// <remarks>
/// A container no longer carries content. When the selected node is a Note, List,
/// or Attachment item, <paramref name="ItemKind"/> names its content kind and
/// exactly one of <paramref name="NoteText"/>, <paramref name="ListEntries"/>, or
/// <paramref name="Attachment"/> is populated. Containers and ordinary Food or
/// Equipment items leave those content members null. Attachment data is metadata
/// only — never bytes and never a path.
/// </remarks>
public sealed record NodeDetails(
    Guid Id,
    NodeKind Kind,
    string Name,
    Guid TypeId,
    string TypeName,
    Guid? ParentContainerId,
    bool IsSystem,
    int ChildCount,
    double? Quantity,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<FieldValueView> FieldValues,
    string? TypeIconKey = null,
    ItemKind? ItemKind = null,
    string? NoteText = null,
    IReadOnlyList<ItemListEntryView>? ListEntries = null,
    ItemAttachmentView? Attachment = null,
    double? MinimumQuantity = null,
    VirtualGroupingMode VirtualGroupingMode = VirtualGroupingMode.Inherit,
    ContainerItemSortField ItemSortField = ContainerItemSortField.Inherit,
    ContainerSortDirection ItemSortDirection = ContainerSortDirection.Inherit,
    int TotalItemCount = 0,
    double TotalItemQuantity = 0);
