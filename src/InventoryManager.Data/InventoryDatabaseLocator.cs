using InventoryManager.Data.Infrastructure;
using Microsoft.Data.Sqlite;

namespace InventoryManager.Data;

/// <summary>
/// Resolves the database that is active right now. The workspace sets it when a
/// database is opened; the context factory reads it for every new context, so
/// switching databases needs no long-lived context.
/// </summary>
public sealed class InventoryDatabaseLocator
{
    private volatile CurrentDatabase? _current;

    public string? DatabasePath => _current?.Path;

    /// <summary>
    /// True when the active database was opened for reading only. Contexts then
    /// use SQLite's read-only mode, and pooled connections are disabled so the
    /// file and its sidecars are left exactly as they were found.
    /// </summary>
    public bool IsReadOnly => _current?.ReadOnly ?? false;

    public string ConnectionString
    {
        get
        {
            CurrentDatabase current = _current
                ?? throw new InvalidOperationException("No inventory database is open.");

            if (current.ReadOnly)
            {
                // Resolved per call on purpose: it re-checks for WAL sidecars, so
                // a writer that appeared since the previous context is read through
                // the ordinary read-only path instead of an immutable snapshot.
                return SqliteConnectionStrings.ReadOnly(current.Path);
            }

            return new SqliteConnectionStringBuilder
            {
                DataSource = current.Path,
                Mode = SqliteOpenMode.ReadWriteCreate,
                ForeignKeys = true,
            }.ToString();
        }
    }

    internal void SetCurrent(string databasePath, bool readOnly = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);
        _current = new CurrentDatabase(Path.GetFullPath(databasePath), readOnly);
    }

    internal void Clear() => _current = null;

    private sealed record CurrentDatabase(string Path, bool ReadOnly);
}
