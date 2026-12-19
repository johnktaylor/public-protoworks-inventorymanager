using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Server.Dtos;

namespace InventoryManager.Server.Mapping;

/// <summary>
/// Maps the Core models onto the HTTP contract. Keeping the mapping in one place
/// makes it obvious that the API adds no domain rules of its own.
/// </summary>
internal static class ApiMapping
{
    public static NodeSummaryDto ToDto(NodeSummary summary) => new(
        summary.Id,
        summary.Kind,
        summary.Name,
        summary.TypeId,
        summary.TypeName,
        summary.ChildCount,
        summary.IsSystem,
        CanEdit(summary.Kind, summary.Id),
        CanMoveOrDelete(summary.Kind, summary.Id),
        CanMoveOrDelete(summary.Kind, summary.Id),
        CanMoveOrDelete(summary.Kind, summary.Id),
        QuantityFor(summary.Kind, summary.ItemKind, summary.Quantity),
        summary.ExpiryDate,
        summary.MaintenanceDate,
        summary.ParentContainerId,
        summary.TypeIconKey,
        summary.ItemKind,
        summary.VirtualGroupingMode,
        summary.ItemSortField,
        summary.ItemSortDirection,
        summary.TotalItemCount,
        summary.TotalItemQuantity);

    public static NodeDetailsDto ToDto(NodeDetails details) => new(
        details.Id,
        details.Kind,
        details.Name,
        details.TypeId,
        details.TypeName,
        details.ChildCount,
        details.IsSystem,
        CanEdit(details.Kind, details.Id),
        CanMoveOrDelete(details.Kind, details.Id),
        CanMoveOrDelete(details.Kind, details.Id),
        CanMoveOrDelete(details.Kind, details.Id),
        QuantityFor(details.Kind, details.ItemKind, details.Quantity),
        details.ExpiryDate,
        details.MaintenanceDate,
        details.ParentContainerId,
        details.TypeIconKey,
        details.ItemKind,
        details.CreatedAt,
        details.UpdatedAt,
        details.FieldValues.Select(ToDto).ToList(),
        details.NoteText,
        details.ListEntries?.Select(ToDto).ToList(),
        details.Attachment is null ? null : ToDto(details.Attachment),
        details.VirtualGroupingMode,
        details.ItemSortField,
        details.ItemSortDirection,
        details.TotalItemCount,
        details.TotalItemQuantity);

    public static VirtualItemGroupDto ToDto(VirtualItemGroup group) => new(
        group.GroupKey,
        group.ContainerId,
        group.Name,
        group.ItemTypeId,
        group.TypeName,
        group.TypeIconKey,
        group.ItemKind,
        group.TotalQuantity,
        group.MinimumQuantity,
        group.ExpiryDate,
        group.MaintenanceDate,
        group.FieldValues.Select(ToDto).ToList(),
        group.Members.Select(ToDto).ToList());

    public static ContainerChildrenViewDto ToDto(ContainerChildrenView view) => new(
        view.ContainerId,
        view.GlobalVirtualGroupingEnabled,
        view.ContainerVirtualGroupingMode,
        view.EffectiveVirtualGroupingEnabled,
        view.Containers.Select(ToDto).ToList(),
        view.Items.Select(ToDto).ToList(),
        view.UngroupedItems.Select(ToDto).ToList(),
        view.VirtualGroups.Select(ToDto).ToList(),
        view.GlobalItemSortField,
        view.GlobalItemSortDirection,
        view.ContainerItemSortField,
        view.ContainerItemSortDirection,
        view.EffectiveItemSortField,
        view.EffectiveItemSortDirection,
        view.TotalItemCount,
        view.TotalItemQuantity);

    public static FieldValueViewDto ToDto(FieldValueView value) => new(
        value.FieldDefinitionId,
        value.Name,
        value.FieldType,
        value.IsRequired,
        value.NumberValue,
        value.TextValue);

    public static ItemListEntryDto ToDto(ItemListEntryView entry) =>
        new(entry.Id, entry.Text, entry.IsChecked);

    public static AttachmentDto ToDto(ItemAttachmentView attachment) => new(
        attachment.FileName,
        attachment.ContentType,
        attachment.Length,
        attachment.Sha256,
        attachment.CreatedAt);

    public static ProfileDto ToDto(InventoryProfileSummary profile) => new(
        profile.Key,
        profile.Name,
        profile.Description,
        profile.DisplayOrder,
        profile.IsBuiltIn);

    public static ItemTypeDto ToDto(ItemTypeDetails type) => new(
        type.Id,
        type.Name,
        type.Kind,
        type.IsBuiltIn,
        type.IconKey,
        type.Fields.Select(ToDto).ToList(),
        type.ProfileKeys ?? []);

    public static ContainerTypeDto ToDto(ContainerTypeDetails type) => new(
        type.Id,
        type.Name,
        type.IsBuiltIn,
        type.IconKey,
        type.Fields.Select(ToDto).ToList(),
        type.ProfileKeys ?? []);

    public static FieldDefinitionDto ToDto(FieldDefinitionDetails definition) => new(
        definition.Id,
        definition.Name,
        definition.FieldType,
        definition.IsRequired,
        definition.DisplayOrder,
        definition.HelpText);

    public static ContainerPathNodeDto ToDto(ContainerPathNode node) => new(
        node.Id,
        node.Name,
        node.TypeId,
        node.TypeName,
        node.IsSystem);

    public static IReadOnlyList<FieldValueInput> ToInputs(IReadOnlyList<FieldValueDto>? values) =>
        values is null
            ? []
            : values
                .Select(value => new FieldValueInput(
                    value.FieldDefinitionId,
                    value.NumberValue,
                    value.TextValue))
                .ToList();

    public static IReadOnlyList<ItemListEntryInput>? ToInputs(
        IReadOnlyList<ItemListEntryDto>? entries) =>
        entries is null
            ? null
            : entries
                .Select(entry => new ItemListEntryInput(
                    entry.Id,
                    entry.Text ?? string.Empty,
                    entry.IsChecked))
                .ToList();

    /// <summary>
    /// Builds the flat parent-picker list. Root is excluded, and each path is the
    /// chain of names below Root joined with <c> / </c>.
    /// </summary>
    public static IReadOnlyList<ContainerChoiceDto> ToContainerChoiceDtos(
        IReadOnlyList<ContainerChoice> containers)
    {
        Dictionary<Guid, ContainerChoice> byId = containers.ToDictionary(container => container.Id);
        List<ContainerChoiceDto> result = [];

        foreach (ContainerChoice container in containers)
        {
            if (container.Id == ReservedContainers.RootId)
            {
                continue;
            }

            List<string> segments = BuildPath(container, byId);

            result.Add(new ContainerChoiceDto(
                container.Id,
                container.Name,
                container.ParentContainerId,
                container.TypeName,
                container.IsSystem,
                string.Join(" / ", segments),
                segments.Count,
                CanEdit(NodeKind.Container, container.Id),
                CanMoveOrDelete(NodeKind.Container, container.Id),
                CanMoveOrDelete(NodeKind.Container, container.Id),
                CanMoveOrDelete(NodeKind.Container, container.Id),
                container.VirtualGroupingMode,
                container.ItemSortField,
                container.ItemSortDirection));
        }

        return result
            .OrderBy(choice => choice.Path, StringComparer.OrdinalIgnoreCase)
            .ThenBy(choice => choice.Id)
            .ToList();
    }

    /// <summary>Root and Unallocated cannot be edited; everything else can.</summary>
    public static bool CanEdit(NodeKind kind, Guid id) =>
        kind == NodeKind.Item || !ReservedContainers.IsImmutable(id);

    /// <summary>Root, the main container, and Unallocated can never be moved, deleted, or duplicated.</summary>
    public static bool CanMoveOrDelete(NodeKind kind, Guid id) =>
        kind == NodeKind.Item || ReservedContainers.IsOrdinary(id);

    /// <summary>
    /// Content kinds store a placeholder quantity of 1; the API reports null so a
    /// Note, List, or Attachment is never presented as a countable supply.
    /// </summary>
    private static double? QuantityFor(NodeKind kind, ItemKind? itemKind, double? quantity) =>
        kind == NodeKind.Item && itemKind is { } value && ItemKindRules.IsContent(value)
            ? null
            : quantity;

    private static List<string> BuildPath(
        ContainerChoice container,
        Dictionary<Guid, ContainerChoice> byId)
    {
        List<string> segments = [];
        HashSet<Guid> seen = [];
        ContainerChoice? current = container;

        while (current is not null && current.Id != ReservedContainers.RootId)
        {
            // A damaged tree must not loop forever while building display text.
            if (!seen.Add(current.Id))
            {
                break;
            }

            segments.Add(current.Name);

            current =
                current.ParentContainerId is Guid parentId &&
                byId.TryGetValue(parentId, out ContainerChoice? parent)
                    ? parent
                    : null;
        }

        segments.Reverse();
        return segments;
    }
}
