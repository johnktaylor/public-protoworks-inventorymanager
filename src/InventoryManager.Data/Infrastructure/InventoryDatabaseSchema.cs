using System.Data.Common;
using System.Text;
using System.Text.RegularExpressions;
using InventoryManager.Core.Errors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Identifies an Inventory Manager database by its migration history before anything
/// is migrated. Opening accepts an older, genuine schema (migrations are then
/// applied after a backup); importing requires the current schema. Unknown or
/// newer migrations and files without a history table are rejected.
/// </summary>
internal static partial class InventoryDatabaseSchema
{
    /// <summary>
    /// Upper bound on rows read from <c>__EFMigrationsHistory</c>. A real database
    /// has one row per migration (a few dozen in this build), so a flooded table
    /// is a crafted or foreign file. EF would materialize every row before the
    /// importer's row budget runs, so the count is checked first.
    /// </summary>
    private const int MaxMigrationsHistoryRows = 1000;

    /// <summary>
    /// Upper bound on one migration id or product version string. EF Core's own
    /// values are a timestamped migration name and a short version number, far
    /// below this; a larger value is crafted input that must not be materialized.
    /// </summary>
    private const int MaxMigrationIdLength = 512;

    private const int MaxProductVersionLength = 512;

    private const string HistoryTableName = "__EFMigrationsHistory";

    /// <summary>
    /// Structural shape of a SQLite table as reported by <c>sqlite_master</c>
    /// and <c>pragma_table_xinfo</c>.
    /// </summary>
    internal enum TableShape
    {
        Missing,
        Plain,
        VirtualOrGenerated,
        HiddenColumns,
    }

    /// <summary>
    /// One column as reported by <c>pragma_table_xinfo</c>. <c>hidden</c> is
    /// non-zero for generated and other hidden columns.
    /// </summary>
    private sealed record TableColumnInfo(string Name, int Hidden);

    /// <summary>
    /// Inspects a table's DDL and <c>pragma_table_xinfo</c> metadata to ensure
    /// it is a plain table with no virtual/generated shape and no hidden columns.
    /// Name matching is case-insensitive because SQLite object names are.
    /// </summary>
    public static async Task<TableShape> InspectTableShapeAsync(
        InventoryDbContext context,
        string table,
        CancellationToken cancellationToken)
    {
        string? sql = await context.Database
            .SqlQueryRaw<string?>(
                "SELECT sql AS \"Value\" FROM sqlite_master WHERE type = 'table' AND name = {0} COLLATE NOCASE",
                table)
            .SingleOrDefaultAsync(cancellationToken);

        if (sql is null)
        {
            return TableShape.Missing;
        }

        if (ContainsVirtualOrGeneratedKeyword(sql))
        {
            return TableShape.VirtualOrGenerated;
        }

        List<TableColumnInfo> columns = await context.Database
            .SqlQueryRaw<TableColumnInfo>(
                "SELECT name AS \"Name\", hidden AS \"Hidden\" FROM pragma_table_xinfo({0})",
                table)
            .ToListAsync(cancellationToken);

        if (columns.Any(column => column.Hidden != 0))
        {
            return TableShape.HiddenColumns;
        }

        return TableShape.Plain;
    }

    [GeneratedRegex(
        @"\b(?:VIRTUAL|GENERATED)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,
        matchTimeoutMilliseconds: 1000)]
    private static partial Regex VirtualOrGeneratedKeywordRegex();

    private static bool ContainsVirtualOrGeneratedKeyword(string sql) =>
        VirtualOrGeneratedKeywordRegex().IsMatch(StripQuotedAndCommentSql(sql));

    /// <summary>
    /// Strips quoted identifiers, string literals, and SQL comments so column
    /// or constraint names such as <c>"VirtualGroupingMode"</c> cannot trigger
    /// keyword detection while unquoted DDL keywords stay intact.
    /// </summary>
    private static string StripQuotedAndCommentSql(string sql)
    {
        StringBuilder builder = new(sql.Length);

        for (int index = 0; index < sql.Length; index++)
        {
            char current = sql[index];

            if (current == '-' && index + 1 < sql.Length && sql[index + 1] == '-')
            {
                index += 2;
                while (index < sql.Length && sql[index] != '\n')
                {
                    index++;
                }

                builder.Append(' ');
                continue;
            }

            if (current == '/' && index + 1 < sql.Length && sql[index + 1] == '*')
            {
                index += 2;
                while (index + 1 < sql.Length && !(sql[index] == '*' && sql[index + 1] == '/'))
                {
                    index++;
                }

                index++;
                builder.Append(' ');
                continue;
            }

            if (current is '\'' or '"' or '`')
            {
                char quote = current;
                index++;
                while (index < sql.Length)
                {
                    if (sql[index] == quote)
                    {
                        if (index + 1 < sql.Length && sql[index + 1] == quote)
                        {
                            index += 2;
                            continue;
                        }

                        break;
                    }

                    index++;
                }

                builder.Append(' ');
                continue;
            }

            if (current == '[')
            {
                index++;
                while (index < sql.Length && sql[index] != ']')
                {
                    index++;
                }

                builder.Append(' ');
                continue;
            }

            builder.Append(current);
        }

        return builder.ToString();
    }

    public static async Task<IReadOnlyList<string>> ReadAppliedMigrationsAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            // EF returns an empty list rather than throwing when the history
            // table is missing, which would make a foreign SQLite file look like
            // a brand-new inventory. Check sqlite_master explicitly first.
            await context.Database.OpenConnectionAsync(cancellationToken);

            await using (DbCommand tableCheck = context.Database.GetDbConnection().CreateCommand())
            {
                tableCheck.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master " +
                    "WHERE type = 'table' AND name = '__EFMigrationsHistory';";

                long tableCount = Convert.ToInt64(await tableCheck.ExecuteScalarAsync(cancellationToken));
                if (tableCount == 0)
                {
                    throw new NotAInventoryDatabaseException();
                }

                tableCheck.CommandText =
                    "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN " +
                    "('Containers', 'ContainerTypes', 'ItemTypes', 'Items');";

                long coreTableCount = Convert.ToInt64(await tableCheck.ExecuteScalarAsync(cancellationToken));
                if (coreTableCount != 4)
                {
                    // A forged history table alone is not an Inventory database.
                    throw new NotAInventoryDatabaseException();
                }
            }

            // A crafted file can define __EFMigrationsHistory as a virtual table
            // or with generated columns that synthesize huge values on read.
            // Check its shape before probing row counts or column lengths.
            if (await InspectTableShapeAsync(context, HistoryTableName, cancellationToken) != TableShape.Plain)
            {
                throw new NotAInventoryDatabaseException(
                    "The selected database's migration history is not an Inventory Manager history " +
                    "and cannot be opened.");
            }

            await EnsureMigrationHistoryIsBoundedAsync(context, cancellationToken);

            return (await context.Database.GetAppliedMigrationsAsync(cancellationToken))
                .OrderBy(id => id, StringComparer.Ordinal)
                .ToList();
        }
        catch (SqliteException exception)
        {
            if (SqliteErrorClassifier.IndicatesNotADatabase(exception))
            {
                // Not a SQLite database, or its schema is corrupt.
                throw new NotAInventoryDatabaseException();
            }

            throw new InventoryFileException(SqliteErrorClassifier.ReadFailureMessage);
        }
    }

    /// <summary>
    /// Rejects a history table that would overwhelm the read below. The count is
    /// capped by a parameter so a flooded table is never scanned in full, and the
    /// longest id and product version are bounded because EF materializes them
    /// as strings.
    /// </summary>
    private static async Task EnsureMigrationHistoryIsBoundedAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        await using DbCommand command = context.Database.GetDbConnection().CreateCommand();
        command.CommandText =
            "SELECT COUNT(*), " +
            "COALESCE(MAX(LENGTH(MigrationId)), 0), " +
            "COALESCE(MAX(LENGTH(ProductVersion)), 0) " +
            "FROM (SELECT MigrationId, ProductVersion FROM __EFMigrationsHistory LIMIT @limit);";

        DbParameter limit = command.CreateParameter();
        limit.ParameterName = "@limit";
        limit.Value = MaxMigrationsHistoryRows + 1;
        command.Parameters.Add(limit);

        await using DbDataReader reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new NotAInventoryDatabaseException();
        }

        long rowCount = reader.GetInt64(0);
        long longestId = reader.GetInt64(1);
        long longestProductVersion = reader.GetInt64(2);

        if (rowCount > MaxMigrationsHistoryRows ||
            longestId > MaxMigrationIdLength ||
            longestProductVersion > MaxProductVersionLength)
        {
            throw new NotAInventoryDatabaseException(
                "The selected database's migration history is not an Inventory Manager history " +
                "and cannot be opened.");
        }
    }

    public static IReadOnlyList<string> GetKnownMigrations(InventoryDbContext context) =>
        context.Database.GetMigrations()
            .OrderBy(id => id, StringComparer.Ordinal)
            .ToList();

    /// <summary>
    /// Opening a database allows a genuine older schema: its applied migrations
    /// must be a prefix of the migrations this build knows.
    /// </summary>
    public static void EnsureCanOpen(
        IReadOnlyList<string> appliedMigrations,
        IReadOnlyList<string> knownMigrations)
    {
        if (appliedMigrations.Count == 0)
        {
            // A non-empty Inventory database has at least the initial migration.
            throw new NotAInventoryDatabaseException();
        }

        if (appliedMigrations.Count > knownMigrations.Count ||
            !appliedMigrations.SequenceEqual(knownMigrations.Take(appliedMigrations.Count)))
        {
            throw new NotAInventoryDatabaseException(
                "The selected database was created by a different or newer version of Inventory Manager " +
                "and cannot be opened. Use a database from this version or restore a backup.");
        }
    }

    /// <summary>Importing requires the exact current schema.</summary>
    public static void EnsureCurrentSchema(
        IReadOnlyList<string> appliedMigrations,
        IReadOnlyList<string> knownMigrations)
    {
        if (!appliedMigrations.SequenceEqual(knownMigrations))
        {
            throw new ImportException(
                "The selected database uses an unsupported schema version. " +
                "Only databases created by this version of Inventory Manager can be imported.");
        }
    }
}
