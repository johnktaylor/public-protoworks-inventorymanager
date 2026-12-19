using InventoryManager.Core.Models;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Sort key for comparing ungrouped ordinary items and virtual item groups uniformly.
/// </summary>
public readonly record struct SortableItemKey(
    string Name,
    string TypeName,
    DateOnly? ExpiryDate,
    DateOnly? MaintenanceDate,
    bool IsGroup,
    Guid Id,
    string GroupKey)
{
    public static SortableItemKey FromItem(NodeSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        return new SortableItemKey(
            summary.Name,
            summary.TypeName,
            summary.ExpiryDate,
            summary.MaintenanceDate,
            IsGroup: false,
            summary.Id,
            string.Empty);
    }

    public static SortableItemKey FromGroup(VirtualItemGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return new SortableItemKey(
            group.Name,
            group.TypeName,
            group.ExpiryDate,
            group.MaintenanceDate,
            IsGroup: true,
            Guid.Empty,
            group.GroupKey);
    }
}

/// <summary>
/// Resolves effective per-container item sort settings and provides deterministic
/// comparisons for items and virtual groups.
/// </summary>
public static class ContainerItemSorter
{
    public static ItemSortField ResolveEffectiveField(
        ItemSortField globalField,
        ContainerItemSortField containerField) =>
        containerField switch
        {
            ContainerItemSortField.Name => ItemSortField.Name,
            ContainerItemSortField.ExpiryDate => ItemSortField.ExpiryDate,
            ContainerItemSortField.MaintenanceDate => ItemSortField.MaintenanceDate,
            _ => Enum.IsDefined(globalField) ? globalField : ItemSortField.Name,
        };

    public static SortDirection ResolveEffectiveDirection(
        SortDirection globalDirection,
        ContainerSortDirection containerDirection) =>
        containerDirection switch
        {
            ContainerSortDirection.Ascending => SortDirection.Ascending,
            ContainerSortDirection.Descending => SortDirection.Descending,
            _ => Enum.IsDefined(globalDirection) ? globalDirection : SortDirection.Ascending,
        };

    public static int Compare(
        SortableItemKey left,
        SortableItemKey right,
        ItemSortField field,
        SortDirection direction)
    {
        int primaryComparison = field switch
        {
            ItemSortField.ExpiryDate => CompareNullableDates(left.ExpiryDate, right.ExpiryDate, direction),
            ItemSortField.MaintenanceDate => CompareNullableDates(left.MaintenanceDate, right.MaintenanceDate, direction),
            _ => CompareNamePrimary(left.Name, right.Name, direction),
        };

        if (primaryComparison != 0)
        {
            return primaryComparison;
        }

        int nameComparison = StringComparer.OrdinalIgnoreCase.Compare(left.Name, right.Name);
        if (nameComparison != 0)
        {
            return nameComparison;
        }

        int typeComparison = StringComparer.OrdinalIgnoreCase.Compare(left.TypeName, right.TypeName);
        if (typeComparison != 0)
        {
            return typeComparison;
        }

        int groupComparison = left.IsGroup.CompareTo(right.IsGroup);
        if (groupComparison != 0)
        {
            return groupComparison;
        }

        return left.IsGroup
            ? StringComparer.Ordinal.Compare(left.GroupKey, right.GroupKey)
            : left.Id.CompareTo(right.Id);
    }

    public static List<NodeSummary> SortItems(
        IReadOnlyList<NodeSummary> items,
        ItemSortField field,
        SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(items);
        List<NodeSummary> sorted = [.. items];
        sorted.Sort((left, right) => Compare(
            SortableItemKey.FromItem(left),
            SortableItemKey.FromItem(right),
            field,
            direction));
        return sorted;
    }

    public static List<VirtualItemGroup> SortGroups(
        IReadOnlyList<VirtualItemGroup> groups,
        ItemSortField field,
        SortDirection direction)
    {
        ArgumentNullException.ThrowIfNull(groups);
        List<VirtualItemGroup> sorted = [.. groups];
        sorted.Sort((left, right) => Compare(
            SortableItemKey.FromGroup(left),
            SortableItemKey.FromGroup(right),
            field,
            direction));
        return sorted;
    }

    private static int CompareNamePrimary(string left, string right, SortDirection direction)
    {
        int comparison = StringComparer.OrdinalIgnoreCase.Compare(left, right);
        return direction == SortDirection.Descending ? -comparison : comparison;
    }

    private static int CompareNullableDates(DateOnly? left, DateOnly? right, SortDirection direction)
    {
        if (left is null && right is null)
        {
            return 0;
        }

        // Undated items always sort after dated items in both directions.
        if (left is null)
        {
            return 1;
        }

        if (right is null)
        {
            return -1;
        }

        int comparison = left.Value.CompareTo(right.Value);
        return direction == SortDirection.Descending ? -comparison : comparison;
    }
}
