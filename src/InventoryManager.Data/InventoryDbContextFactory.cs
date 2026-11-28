using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data;

/// <summary>
/// Creates a context bound to the workspace's current database path. Options are
/// rebuilt per context because the active database changes at runtime, which the
/// fixed options of <c>AddDbContextFactory</c> cannot express.
/// </summary>
public sealed class InventoryDbContextFactory : IDbContextFactory<InventoryDbContext>
{
    private readonly InventoryDatabaseLocator _locator;

    public InventoryDbContextFactory(InventoryDatabaseLocator locator)
    {
        _locator = locator;
    }

    public InventoryDbContext CreateDbContext()
    {
        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(_locator.ConnectionString)
            .Options;

        return new InventoryDbContext(options);
    }
}
