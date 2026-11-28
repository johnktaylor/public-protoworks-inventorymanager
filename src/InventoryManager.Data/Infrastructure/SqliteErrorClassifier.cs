using Microsoft.Data.Sqlite;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Classifies SQLite failures without exposing SQLite messages to users.
/// </summary>
internal static class SqliteErrorClassifier
{
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;

    public static bool IndicatesNotADatabase(SqliteException exception) =>
        exception.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase;

    public const string ReadFailureMessage =
        "The database could not be read. Check that it is not locked, damaged, or on a full disk.";
}
