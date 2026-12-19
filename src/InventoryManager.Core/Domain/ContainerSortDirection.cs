namespace InventoryManager.Core.Domain;

/// <summary>
/// Per-container override for <see cref="SortDirection"/>.
/// </summary>
public enum ContainerSortDirection
{
    Inherit = 0,
    Ascending = 1,
    Descending = 2,
}
