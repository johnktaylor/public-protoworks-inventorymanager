using Microsoft.Data.Sqlite;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Connection strings that keep a read-only open from leaving anything behind.
/// </summary>
internal static class SqliteConnectionStrings
{
    /// <summary>
    /// A read-only connection to <paramref name="databasePath"/>.
    /// </summary>
    /// <remarks>
    /// <para>
    /// SQLite creates <c>-shm</c> (and recovers a hot <c>-wal</c>) when it opens a
    /// WAL database read-only from a writable directory, even though the
    /// connection itself cannot write. The read-only mode here would then leave
    /// files behind, so a database with an existing <c>-wal</c>, <c>-shm</c>, or
    /// rollback <c>-journal</c> is opened with plain read-only mode (its sidecars
    /// already exist and the reader sees committed data), and a database with no
    /// sidecars is opened with <c>immutable=1</c>, which reads the main file
    /// without creating any.
    /// </para>
    /// <para>
    /// Trade-off: <c>immutable=1</c> promises the file never changes while the
    /// handle is open. If a writer starts after the no-sidecar decision, SQLite
    /// has already cached the assumption, and a long-lived read could see stale or
    /// torn data until the connection is reopened. The decision is therefore made
    /// per connection string, which
    /// <see cref="InventoryDatabaseLocator.ConnectionString"/> resolves per context
    /// (see also <see cref="InventoryManager.Data.InventoryDbContextFactory"/>), so
    /// every unit of work re-checks for sidecars and picks the mode that matches
    /// the file as it is then. Applications that keep one connection open across
    /// writes must not use this method; the desktop app and the MCP host only hold
    /// a connection for the length of one query.
    /// </para>
    /// <para>
    /// A <c>-wal</c> that survives without its <c>-shm</c> (a writer that crashed,
    /// or a sidecar someone removed) still counts as live for an application-owned
    /// read: SQLite may recreate the <c>-shm</c> while reading, which is a better
    /// outcome than reading only the main file and silently missing the tail of
    /// the WAL. An <em>external import</em> is stricter: it must never write to
    /// the source directory, so <see cref="InventoryManager.Data.Transfer.ExternalDatabaseReader"/>
    /// rejects a WAL without its SHM before opening it.
    /// </para>
    /// </remarks>
    public static string ReadOnly(string databasePath)
    {
        string fullPath = Path.GetFullPath(databasePath);
        bool hasSidecars = HasSidecars(fullPath);

        string dataSource = hasSidecars
            ? fullPath
            : new Uri(fullPath).AbsoluteUri + "?immutable=1";

        return new SqliteConnectionStringBuilder
        {
            DataSource = dataSource,
            Mode = SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();
    }

    /// <summary>
    /// True when the database has a live sidecar: a WAL or its shared-memory
    /// index, or a rollback journal that may still hold an unfinished
    /// transaction. A cleanly closed database has none, so a sidecar means the
    /// file is live and must not be read as immutable.
    /// </summary>
    private static bool HasSidecars(string databasePath) =>
        File.Exists(databasePath + "-wal") ||
        File.Exists(databasePath + "-shm") ||
        File.Exists(databasePath + "-journal");
}
