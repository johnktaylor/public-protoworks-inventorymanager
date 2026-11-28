using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace InventoryManager.Data;

/// <summary>
/// Lets <c>dotnet ef</c> create the context without starting the desktop app.
/// Migrations only need the model, so the design-time connection points at a
/// temporary file and is never opened by adding a migration.
/// </summary>
public sealed class InventoryDbContextDesignTimeFactory : IDesignTimeDbContextFactory<InventoryDbContext>
{
    public InventoryDbContext CreateDbContext(string[] args)
    {
        string databasePath = Path.Combine(Path.GetTempPath(), "inventorymanager-design-time.db");

        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = databasePath }.ToString())
            .Options;

        return new InventoryDbContext(options);
    }
}
