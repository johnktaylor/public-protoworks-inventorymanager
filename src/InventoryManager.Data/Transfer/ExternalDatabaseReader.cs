using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Data.Infrastructure;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// Imports another Inventory Manager database by taking one consistent online-backup
/// snapshot in a private temporary directory. The source is opened read-only and
/// its database content is never modified; the private copy is the only file read
/// for the import.
/// </summary>
internal static class ExternalDatabaseReader
{
    public static async Task<ImportDocument> ReadAsync(
        string sourcePath,
        TimeProvider timeProvider,
        ImportExportOptions options,
        CancellationToken cancellationToken)
    {
        string fullPath = Path.GetFullPath(sourcePath);

        if (!PathIdentity.IsRegularFile(fullPath))
        {
            throw new ImportException("The source database was not found.");
        }

        // A non-empty rollback journal means an unfinished write: SQLite would
        // have to modify the source to recover it, which an import must never
        // do. A zero-length journal is what a clean close can leave behind, and
        // SQLite ignores it, so it is not a reason to refuse the source.
        if (HasHotJournal(fullPath))
        {
            throw new ImportException(
                "The source database has an unfinished transaction (a journal file is present). " +
                "Open it in the application, close it normally, and try again.");
        }

        // A WAL without its SHM is a crashed or incomplete source. Opening it
        // read-only would make SQLite create the missing SHM in the source
        // directory, which an import must never do. Refuse it instead.
        //
        // A WAL that still has its SHM is read through a plain read-only open.
        // SQLite may update the SHM's read marks in place; the database, WAL,
        // and directory contents are left alone. That sidecar-content write is
        // the documented exception to "source byte-for-byte unchanged".
        if (File.Exists(fullPath + "-wal") && !File.Exists(fullPath + "-shm"))
        {
            throw new ImportException(
                "The source database has a write-ahead log without its shared-memory file. " +
                "Open it in the application, close it normally, and try again.");
        }

        long sourceBytes = new FileInfo(fullPath).Length;

        // A WAL or rollback journal is part of the source content and is copied
        // too, so the budget covers the sidecars as well as the main file.
        foreach (string suffix in new[] { "-wal", "-journal", "-shm" })
        {
            FileInfo sidecar = new(fullPath + suffix);

            if (sidecar.Exists)
            {
                sourceBytes += sidecar.Length;
            }
        }

        if (sourceBytes > options.Limits.MaxSourceFileBytes)
        {
            throw new ImportException(
                $"The source database is larger than the {options.Limits.FileSizeLimitText} import limit.");
        }

        if (!ImportStaging.TryCreateDirectory(out string temporaryDirectory))
        {
            throw new ImportException("The import staging folder is not safe to use.");
        }

        string temporaryPath = Path.Combine(temporaryDirectory, "source.db");

        try
        {
            // The source can gain or lose a sidecar between the checks above and
            // the backup below. DatabaseBackup.CopyToAsync re-checks the sidecar
            // set immediately before it opens the source, which handles the
            // deterministic case. A concurrent writer can still change the
            // sidecar set between that check and the open, so a race remains; the
            // read-only open then sees whatever the writer left behind.

            // SQLite's online backup reads a consistent snapshot from the
            // read-only source, including a live WAL, in one operation.
            try
            {
                await DatabaseBackup.CopyToAsync(
                    fullPath,
                    temporaryPath,
                    DatabaseBackupSource.ExternalSource,
                    cancellationToken: cancellationToken);
            }
            catch (SqliteException exception)
            {
                throw MapSqliteFailure(exception);
            }
            catch (InventoryFileException exception)
            {
                throw new ImportException(exception.Message);
            }

            // The source can grow while the backup runs; re-check the actual
            // private copy before reading it.
            long copiedBytes = GetCopySize(temporaryPath);

            if (copiedBytes > options.Limits.MaxSourceFileBytes)
            {
                throw new ImportException(
                    $"The source database is larger than the {options.Limits.FileSizeLimitText} import limit.");
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(
                    temporaryPath,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            return await ReadCopyAsync(temporaryPath, timeProvider, options, cancellationToken);
        }
        finally
        {
            TryDeleteDirectory(temporaryDirectory);
        }
    }

    private static async Task<ImportDocument> ReadCopyAsync(
        string temporaryPath,
        TimeProvider timeProvider,
        ImportExportOptions options,
        CancellationToken cancellationToken)
    {
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = temporaryPath,
            Mode = SqliteOpenMode.ReadWrite,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();

        DbContextOptions<InventoryDbContext> contextOptions = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(connectionString)
            .Options;

        await using InventoryDbContext context = new(contextOptions);

        try
        {
            // Identity is read from __EFMigrationsHistory. A crafted source can
            // define that table with generated columns that synthesise huge rows;
            // check its shape before EF reads it.
            await VerifyTableShapeAsync(context, HistoryTableName, cancellationToken);

            IReadOnlyList<string> appliedMigrations =
                await InventoryDatabaseSchema.ReadAppliedMigrationsAsync(context, cancellationToken);

            InventoryDatabaseSchema.EnsureCurrentSchema(
                appliedMigrations,
                InventoryDatabaseSchema.GetKnownMigrations(context));

            // A crafted source can define an expected table as a view or a table
            // with generated columns, which synthesises huge values from a tiny
            // file. Every object the reader depends on must be a real table.
            await VerifyExpectedTablesAsync(context, cancellationToken);

            long rowCount = await CountRowsAsync(context, cancellationToken);

            if (rowCount > options.Limits.MaxExternalRows)
            {
                throw new ImportException(
                    $"The source contains more than {options.Limits.MaxExternalRows} rows, " +
                    "which exceeds the import limit.");
            }

            await VerifyTextBudgetsAsync(context, options.Limits, cancellationToken);

            ImportDocument document = new()
            {
                Manifest = new ManifestInfo(
                    JsonLinesFormat.FormatVersion,
                    timeProvider.GetUtcNow(),
                    options.AppVersion),
            };

            await foreach (ContainerType type in context.ContainerTypes
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ContainerTypes.Add(new ImportedContainerType(
                    type.Id,
                    type.Name,
                    type.IsBuiltIn,
                    type.IsSystem,
                    type.DisplayOrder,
                    Line: 0,
                    IconKey: type.IconKey));
            }

            await foreach (ItemType type in context.ItemTypes
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ItemTypes.Add(new ImportedItemType(
                    type.Id,
                    type.Name,
                    type.Kind,
                    type.IsBuiltIn,
                    type.DisplayOrder,
                    Line: 0,
                    IconKey: type.IconKey));
            }

            await foreach (ContainerFieldDefinition definition in context.ContainerFieldDefinitions
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ContainerFieldDefinitions.Add(new ImportedContainerFieldDefinition(
                    definition.Id,
                    definition.ContainerTypeId,
                    definition.Name,
                    definition.FieldType,
                    definition.IsRequired,
                    definition.DisplayOrder,
                    definition.HelpText,
                    Line: 0));
            }

            await foreach (ItemFieldDefinition definition in context.ItemFieldDefinitions
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ItemFieldDefinitions.Add(new ImportedItemFieldDefinition(
                    definition.Id,
                    definition.ItemTypeId,
                    definition.Name,
                    definition.FieldType,
                    definition.IsRequired,
                    definition.DisplayOrder,
                    definition.HelpText,
                    Line: 0));
            }

            await foreach (var container in context.Containers
                               .AsNoTracking()
                               .Select(c => new
                               {
                                   c.Id,
                                   c.Name,
                                   c.ContainerTypeId,
                                   c.ParentContainerId,
                                   c.CreatedAt,
                                   c.UpdatedAt
                               })
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.Containers.Add(new ImportedContainer(
                    container.Id,
                    container.Name,
                    container.ContainerTypeId,
                    container.ParentContainerId,
                    container.CreatedAt,
                    container.UpdatedAt,
                    Line: 0));
            }

            await foreach (ItemNote note in context.ItemNotes
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ItemNotes.Add(new ImportedItemNote(
                    note.ItemId,
                    note.Text,
                    Line: 0));
            }

            await foreach (ItemListEntry item in context.ItemListEntries
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ItemListEntries.Add(new ImportedItemListEntry(
                    item.Id,
                    item.ItemId,
                    item.Text,
                    item.IsChecked,
                    item.DisplayOrder,
                    Line: 0));
            }

            await foreach (Item item in context.Items
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.Items.Add(new ImportedItem(
                    item.Id,
                    item.Name,
                    item.ItemTypeId,
                    item.ContainerId,
                    item.Quantity,
                    item.ExpiryDate,
                    item.MaintenanceDate,
                    item.CreatedAt,
                    item.UpdatedAt,
                    Line: 0,
                    MinimumQuantity: item.MinimumQuantity));
            }

            await foreach (ContainerFieldValue value in context.ContainerFieldValues
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ContainerFieldValues.Add(new ImportedContainerFieldValue(
                    value.Id,
                    value.ContainerId,
                    value.FieldDefinitionId,
                    value.NumberValue,
                    value.TextValue,
                    Line: 0));
            }

            await foreach (ItemFieldValue value in context.ItemFieldValues
                               .AsNoTracking()
                               .AsAsyncEnumerable()
                               .WithCancellation(cancellationToken))
            {
                document.ItemFieldValues.Add(new ImportedItemFieldValue(
                    value.Id,
                    value.ItemId,
                    value.FieldDefinitionId,
                    value.NumberValue,
                    value.TextValue,
                    Line: 0));
            }

            // Read the metadata first and check each declared length before the
            // blob is materialised. The stored size is selected as well, so a row
            // whose blob is larger than it declares is rejected before the bytes
            // are loaded. The document retains the bytes, so the cumulative
            // budget bounds peak memory to the database-wide cap.
            IQueryable<AttachmentMetadata> attachmentRows = context.ItemAttachments
                .AsNoTracking()
                .OrderBy(attachment => attachment.ItemId)
                .Select(attachment => new AttachmentMetadata(
                    attachment.ItemId,
                    attachment.FileName,
                    attachment.ContentType,
                    attachment.Length,
                    attachment.Sha256,
                    attachment.Content.Length));

            // Materialise the metadata first: the blob read below is a second
            // operation, and EF Core does not allow starting one while an async
            // enumeration over the same context is still active. The metadata is
            // small (no bytes), so buffering it is bounded by the row cap.
            List<AttachmentMetadata> attachmentMetadata =
                await attachmentRows.ToListAsync(cancellationToken);

            long attachmentBudget = Math.Min(
                options.Limits.MaxAttachmentBytes,
                ItemContentRules.MaxAttachmentBytesPerDatabase);
            long attachmentBytes = 0;

            foreach (AttachmentMetadata row in attachmentMetadata)
            {
                // The name comes from the source and is echoed in a message, so
                // make it safe for the desktop and MCP error text.
                string displayName = ItemContentRules.FormatForMessage(row.FileName);

                if (row.Length <= 0 || row.Length > ItemContentRules.MaxAttachmentBytes)
                {
                    throw new ImportException(
                        $"Attachment '{displayName}' must be between 1 and " +
                        $"{ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytes)}.");
                }

                if (row.StoredLength != row.Length)
                {
                    throw new ImportException(
                        $"Attachment '{displayName}' has {row.StoredLength} bytes but declares {row.Length}.");
                }

                attachmentBytes += row.Length;

                if (attachmentBytes > attachmentBudget)
                {
                    throw new ImportException(
                        $"The source contains more than {options.Limits.AttachmentBudgetText} of attachments, " +
                        "which exceeds the import limit.");
                }

                byte[] content = await context.ItemAttachments
                    .AsNoTracking()
                    .Where(attachment => attachment.ItemId == row.ItemId)
                    .Select(attachment => attachment.Content)
                    .FirstAsync(cancellationToken);

                document.ItemAttachments.Add(new ImportedItemAttachment(
                    row.ItemId,
                    row.FileName,
                    row.ContentType,
                    row.Length,
                    row.Sha256,
                    line: 0)
                {
                    Content = content,
                });
            }

            new ImportBudget(options.Limits).EnsureDocumentFits(document);
            return document;
        }
        catch (ImportException)
        {
            throw;
        }
        catch (NotAInventoryDatabaseException exception)
        {
            throw new ImportException(exception.Message);
        }
        catch (InventoryFileException exception)
        {
            throw new ImportException(exception.Message);
        }
        catch (SqliteException exception)
        {
            throw MapSqliteFailure(exception);
        }
        catch (Exception exception) when (
            exception is ArgumentException or FormatException or InvalidOperationException or
                OverflowException or InvalidCastException)
        {
            throw new ImportException("The source contains invalid data.");
        }
    }

    private static ImportException MapSqliteFailure(SqliteException exception) =>
        SqliteErrorClassifier.IndicatesNotADatabase(exception)
            ? new ImportException("The selected file is not an Inventory Manager database.")
            : new ImportException(SqliteErrorClassifier.ReadFailureMessage);

    /// <summary>
    /// True for a rollback journal that holds an unfinished transaction. An empty
    /// journal is a leftover from a clean close and is ignored by SQLite, so it
    /// must not block the import.
    /// </summary>
    private static bool HasHotJournal(string databasePath)
    {
        try
        {
            FileInfo journal = new(databasePath + "-journal");
            return journal.Exists && journal.Length > 0;
        }
        catch (IOException)
        {
            // The journal disappeared while it was inspected, so it is gone
            // rather than hot.
            return false;
        }
    }

    private static long GetCopySize(string temporaryPath)
    {
        long bytes = new FileInfo(temporaryPath).Length;

        foreach (string suffix in new[] { "-wal", "-journal", "-shm" })
        {
            FileInfo sidecar = new(temporaryPath + suffix);

            if (sidecar.Exists)
            {
                bytes += sidecar.Length;
            }
        }

        return bytes;
    }

    private static readonly string[] ExpectedTables =
    [
        "ContainerTypes",
        "ItemTypes",
        "ContainerFieldDefinitions",
        "ItemFieldDefinitions",
        "Containers",
        "Items",
        "ContainerFieldValues",
        "ItemFieldValues",
        "ItemNotes",
        "ItemListEntries",
        "ItemAttachments",
    ];

    private const string HistoryTableName = "__EFMigrationsHistory";

    /// <summary>
    /// The attachment fields needed to validate a blob before it is loaded. The
    /// stored blob size is read with <c>length()</c> so a row that lies about its
    /// declared length is rejected without transferring the bytes.
    /// </summary>
    private sealed record AttachmentMetadata(
        Guid ItemId,
        string FileName,
        string? ContentType,
        long Length,
        string Sha256,
        int StoredLength);

    private static async Task VerifyExpectedTablesAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        List<string> tables = await context.Database
            .SqlQueryRaw<string>("SELECT name AS \"Value\" FROM sqlite_master WHERE type = 'table'")
            .ToListAsync(cancellationToken);

        HashSet<string> names = new(tables, StringComparer.OrdinalIgnoreCase);

        foreach (string expected in ExpectedTables)
        {
            if (!names.Contains(expected))
            {
                throw new ImportException(
                    $"The source is missing the expected table '{expected}'. " +
                    "The file is not an Inventory Manager database or its schema is unsupported.");
            }
        }

        // A crafted source can define an expected table as a virtual table or add
        // a generated column that synthesises a huge value from a tiny file. The
        // length pre-checks below would compute those values on the server, so
        // refuse the table shape before probing any length.
        foreach (string expected in ExpectedTables)
        {
            if (!await VerifyTableShapeAsync(context, expected, cancellationToken))
            {
                throw new ImportException(
                    $"The source table '{expected}' could not be verified. " +
                    "The file is not an Inventory Manager database or its schema is unsupported.");
            }
        }
    }

    /// <summary>
    /// Verifies that a table is a plain table with no virtual/generated shape and
    /// no hidden columns. Returns false when the table (or its SQL) is absent, so
    /// callers decide whether absence is fatal. Name matching is case-insensitive
    /// because SQLite object names are.
    /// </summary>
    private static async Task<bool> VerifyTableShapeAsync(
        InventoryDbContext context,
        string table,
        CancellationToken cancellationToken)
    {
        InventoryDatabaseSchema.TableShape shape =
            await InventoryDatabaseSchema.InspectTableShapeAsync(context, table, cancellationToken);

        return shape switch
        {
            InventoryDatabaseSchema.TableShape.Missing => false,
            InventoryDatabaseSchema.TableShape.VirtualOrGenerated => throw new ImportException(
                $"The source table '{table}' is a virtual or generated table, " +
                "which an import does not support."),
            InventoryDatabaseSchema.TableShape.HiddenColumns => throw new ImportException(
                $"The source table '{table}' has generated or hidden columns, " +
                "which an import does not support."),
            _ => true,
        };
    }

    /// <summary>
    /// Bounds every text column before a row is materialised. A hostile source
    /// can hide a huge value behind a view or a generated column; the aggregate
    /// queries read only the length, never the text, so the check itself cannot
    /// exhaust memory.
    /// </summary>
    private static async Task VerifyTextBudgetsAsync(
        InventoryDbContext context,
        ImportLimits limits,
        CancellationToken cancellationToken)
    {
        long cumulative = 0;

        cumulative = await AddTextColumnAsync(
            context.ContainerTypes.Select(type => (string?)type.Name),
            NameRules.MaxTypeNameLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemTypes.Select(type => (string?)type.Name),
            NameRules.MaxTypeNameLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ContainerFieldDefinitions.Select(definition => definition.Name),
            NameRules.MaxFieldNameLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ContainerFieldDefinitions.Select(definition => definition.HelpText),
            NameRules.MaxHelpTextLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemFieldDefinitions.Select(definition => definition.Name),
            NameRules.MaxFieldNameLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemFieldDefinitions.Select(definition => definition.HelpText),
            NameRules.MaxHelpTextLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.Containers.Select(container => (string?)container.Name),
            NameRules.MaxNodeNameLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.Items.Select(item => (string?)item.Name),
            NameRules.MaxNodeNameLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemNotes.Select(note => note.Text),
            ItemContentRules.MaxNotesLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemListEntries.Select(entry => (string?)entry.Text),
            ItemContentRules.MaxListItemTextLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ContainerFieldValues.Select(value => value.TextValue),
            limits.MaxTextValueLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemFieldValues.Select(value => value.TextValue),
            limits.MaxTextValueLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemAttachments.Select(attachment => (string?)attachment.FileName),
            ItemContentRules.MaxAttachmentFileNameLength,
            cumulative,
            limits,
            cancellationToken);
        await AddTextColumnAsync(
            context.ItemAttachments.Select(attachment => attachment.ContentType),
            ItemContentRules.MaxAttachmentContentTypeLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ContainerTypes.Select(type => type.IconKey),
            TypeIconKeys.MaxLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemTypes.Select(type => type.IconKey),
            TypeIconKeys.MaxLength,
            cumulative,
            limits,
            cancellationToken);
        cumulative = await AddTextColumnAsync(
            context.ItemAttachments.Select(attachment => (string?)attachment.Sha256),
            64,
            cumulative,
            limits,
            cancellationToken);

        // Enum columns are stored as TEXT but are not exposed as strings by the
        // entity projection, so probe them directly. The identifiers are this
        // class's own constants, never caller input.
        cumulative = await AddRawTextColumnAsync(
            context, "ItemTypes", "Kind", 32, cumulative, limits, cancellationToken);
        cumulative = await AddRawTextColumnAsync(
            context, "ContainerFieldDefinitions", "FieldType", 32, cumulative, limits, cancellationToken);
        cumulative = await AddRawTextColumnAsync(
            context, "ItemFieldDefinitions", "FieldType", 32, cumulative, limits, cancellationToken);
        cumulative = await AddRawTextColumnAsync(
            context, "Containers", "VirtualGroupingMode", 32, cumulative, limits, cancellationToken);
        cumulative = await AddRawTextColumnAsync(
            context, "Containers", "ItemSortField", 32, cumulative, limits, cancellationToken);
        await AddRawTextColumnAsync(
            context, "Containers", "ItemSortDirection", 32, cumulative, limits, cancellationToken);
    }

    private static async Task<long> AddRawTextColumnAsync(
        InventoryDbContext context,
        string table,
        string column,
        int maxPerRow,
        long cumulative,
        ImportLimits limits,
        CancellationToken cancellationToken)
    {
        // The identifiers are this class's own constants, never caller input, so
        // the SQL is built once here rather than parameterised (SQLite cannot
        // parameterise an identifier).
        int? longest = (int?)await ScalarLongAsync(
            context,
            "SELECT MAX(LENGTH(\"" + column + "\")) FROM \"" + table + "\"",
            cancellationToken);

        if (longest is int length && length > maxPerRow)
        {
            throw new ImportException(
                $"The source contains a text value longer than {maxPerRow} characters, " +
                "which exceeds the import limit.");
        }

        long? total = await ScalarLongAsync(
            context,
            "SELECT SUM(LENGTH(\"" + column + "\")) FROM \"" + table + "\"",
            cancellationToken);

        cumulative += total ?? 0;

        if (cumulative > limits.MaxCumulativeTextBytes)
        {
            throw new ImportException(
                $"The source contains more than {limits.TextBudgetText} of text, " +
                "which exceeds the import limit.");
        }

        return cumulative;
    }

    private static async Task<long?> ScalarLongAsync(
        InventoryDbContext context,
        string sql,
        CancellationToken cancellationToken)
    {
        await context.Database.OpenConnectionAsync(cancellationToken);
        await using System.Data.Common.DbCommand command =
            context.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;

        object? value = await command.ExecuteScalarAsync(cancellationToken);

        return value is null or DBNull
            ? null
            : Convert.ToInt64(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<long> AddTextColumnAsync(
        IQueryable<string?> column,
        int maxPerRow,
        long cumulative,
        ImportLimits limits,
        CancellationToken cancellationToken)
    {
        // The projection is cast to int? so an empty table or a column of only
        // nulls yields null instead of making the max aggregate throw.
        int? longest = await column.MaxAsync(value => (int?)value!.Length, cancellationToken);

        if (longest is int length && length > maxPerRow)
        {
            throw new ImportException(
                $"The source contains a text value longer than {maxPerRow} characters, " +
                "which exceeds the import limit.");
        }

        long? total = await column.SumAsync(value => (long?)value!.Length, cancellationToken);
        cumulative += total ?? 0;

        if (cumulative > limits.MaxCumulativeTextBytes)
        {
            throw new ImportException(
                $"The source contains more than {limits.TextBudgetText} of text, " +
                "which exceeds the import limit.");
        }

        return cumulative;
    }

    private static async Task<long> CountRowsAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        long count = 0;
        count += await context.ContainerTypes.CountAsync(cancellationToken);
        count += await context.ItemTypes.CountAsync(cancellationToken);
        count += await context.ContainerFieldDefinitions.CountAsync(cancellationToken);
        count += await context.ItemFieldDefinitions.CountAsync(cancellationToken);
        count += await context.Containers.CountAsync(cancellationToken);
        count += await context.Items.CountAsync(cancellationToken);
        count += await context.ContainerFieldValues.CountAsync(cancellationToken);
        count += await context.ItemFieldValues.CountAsync(cancellationToken);
        count += await context.ItemNotes.CountAsync(cancellationToken);
        count += await context.ItemListEntries.CountAsync(cancellationToken);
        count += await context.ItemAttachments.CountAsync(cancellationToken);
        return count;
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            // The reader uses Pooling=false, so its context cannot keep the copy
            // open after disposal. Cleanup is best effort and must never replace
            // the import's real result with a cleanup failure.
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception)
        {
            // The import has already completed or failed; a leftover private
            // temp directory is cleaned on a later startup.
        }
    }
}
