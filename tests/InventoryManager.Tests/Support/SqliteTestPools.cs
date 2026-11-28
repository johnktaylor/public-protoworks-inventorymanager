using Microsoft.Data.Sqlite;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Clears the connection pool for one test database only. The process-wide
/// <c>ClearAllPools</c> would close connections owned by tests running in
/// parallel, so it must not be used here.
/// </summary>
public static class SqliteTestPools
{
    public static void ClearPool(string databasePath)
    {
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString();

        using SqliteConnection connection = new(connectionString);
        SqliteConnection.ClearPool(connection);
    }
}
