using InventoryManager.Data;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Server.Hosting;

/// <summary>
/// A context factory bound to one database path for the lifetime of a running
/// server. The desktop's <c>InventoryDatabaseLocator</c> is mutable: it is
/// cleared and set again when the user switches databases. A request that
/// outlives a timed-out server stop must not be able to reach the next database,
/// so every context the server opens comes from this immutable factory.
/// </summary>
/// <remarks>
/// The connection string matches the desktop's read-write locator: the same
/// pool key, <c>ForeignKeys=true</c>, and <c>ReadWriteCreate</c>. The database
/// already exists because the workspace opened it before the server started.
/// </remarks>
internal sealed class ServerDbContextFactory : IDbContextFactory<InventoryDbContext>
{
    private readonly string _connectionString;

    public ServerDbContextFactory(string databasePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString();
    }

    public InventoryDbContext CreateDbContext()
    {
        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(_connectionString)
            .Options;

        return new InventoryDbContext(options);
    }
}
