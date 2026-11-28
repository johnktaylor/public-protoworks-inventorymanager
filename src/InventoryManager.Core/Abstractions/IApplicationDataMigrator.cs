namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Performs the one-time copy of legacy application data into Inventory
/// Manager's application-data root.
/// </summary>
public interface IApplicationDataMigrator
{
    Task MigrateAsync(CancellationToken cancellationToken = default);
}
