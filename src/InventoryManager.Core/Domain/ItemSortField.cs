namespace InventoryManager.Core.Domain;

/// <summary>
/// Database-wide sort field applied to items and virtual groups inside a container.
/// </summary>
public enum ItemSortField
{
    Name = 0,
    ExpiryDate = 1,
    MaintenanceDate = 2,
}
