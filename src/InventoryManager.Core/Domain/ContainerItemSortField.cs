namespace InventoryManager.Core.Domain;

/// <summary>
/// Per-container override for <see cref="ItemSortField"/>.
/// </summary>
public enum ContainerItemSortField
{
    Inherit = 0,
    Name = 1,
    ExpiryDate = 2,
    MaintenanceDate = 3,
}
