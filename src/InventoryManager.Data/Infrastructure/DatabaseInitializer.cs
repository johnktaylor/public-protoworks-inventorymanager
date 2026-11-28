using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Brings a database file to a usable state: verify that an existing file is a
/// Inventory Manager database, back it up if migrations are pending, apply them,
/// enable WAL, seed missing reserved records, and verify the reserved structure.
/// </summary>
public sealed class DatabaseInitializer
{
    private readonly TimeProvider _timeProvider;
    private readonly IInventoryProfileCatalog _profileCatalog;

    public DatabaseInitializer(
        IDbContextFactory<InventoryDbContext> contextFactory,
        TimeProvider timeProvider,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        ArgumentNullException.ThrowIfNull(contextFactory);
        _timeProvider = timeProvider;
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    /// <param name="databasePath">The database file to open.</param>
    /// <param name="isNewlyCreated">
    /// True only when the caller has just created the file. Existing files are
    /// always verified, even when the main file is zero bytes and all content is
    /// still in a sidecar.
    /// </param>
    /// <param name="readOnly">
    /// When true, nothing about the file may change. Backups, migrations, WAL,
    /// and seeding are skipped, and a database that still needs a migration is
    /// rejected so the caller can ask for a normal open.
    /// </param>
    /// <param name="cancellationToken">Cancels the open.</param>
    public Task InitializeAsync(
        string databasePath,
        bool isNewlyCreated = false,
        bool readOnly = false,
        CancellationToken cancellationToken = default) =>
        InitializeAsync(databasePath, isNewlyCreated, readOnly, defaultProfileKey: null, cancellationToken);

    public async Task InitializeAsync(
        string databasePath,
        bool isNewlyCreated,
        bool readOnly,
        string? defaultProfileKey,
        CancellationToken cancellationToken = default)
    {
        // Both paths take the lock, so a read-only open cannot observe a
        // half-migrated file while another process is upgrading it. The lock file
        // lives under the temporary directory, so it never changes the database.
        using (await DatabaseInitializationLock.AcquireAsync(databasePath, cancellationToken: cancellationToken))
        {
            if (readOnly)
            {
                // The lock is the only shared step: a read-only open writes no
                // backup, migration, WAL switch, or seeded row, and leaves the
                // database and its sidecars byte-for-byte unchanged.
                await InitializeReadOnlyAsync(databasePath, cancellationToken);
                return;
            }

            await InitializeCoreAsync(databasePath, isNewlyCreated, defaultProfileKey, cancellationToken);
        }
    }

    private static async Task InitializeReadOnlyAsync(
        string databasePath,
        CancellationToken cancellationToken)
    {
        // A read-only connection cannot roll back an unfinished transaction, and
        // doing so would change the file. Fail clearly instead of surfacing a
        // raw SQLite "attempt to write a readonly database" error.
        if (HasHotJournal(databasePath))
        {
            throw new InventoryFileException(
                "The database has an unfinished transaction (a journal file is present). " +
                "Open it without --read-only so the transaction can be rolled back.");
        }

        string connectionString = SqliteConnectionStrings.ReadOnly(databasePath);

        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(connectionString)
            .Options;

        await using InventoryDbContext context = new(options);

        IReadOnlyList<string> appliedMigrations =
            await InventoryDatabaseSchema.ReadAppliedMigrationsAsync(context, cancellationToken);
        IReadOnlyList<string> knownMigrations = InventoryDatabaseSchema.GetKnownMigrations(context);

        InventoryDatabaseSchema.EnsureCanOpen(appliedMigrations, knownMigrations);

        if (!appliedMigrations.SequenceEqual(knownMigrations, StringComparer.Ordinal))
        {
            throw new InventoryFileException(
                "The database uses an older schema and needs a migration. Start without --read-only " +
                "so the application can back it up and upgrade it.");
        }

        // Reading the reserved structure is safe; anything that writes is not.
        await VerifyReservedStructureAsync(context, cancellationToken);
    }

    private async Task InitializeCoreAsync(
        string databasePath,
        bool isNewlyCreated,
        string? defaultProfileKey,
        CancellationToken cancellationToken)
    {
        bool hasHotJournal = !isNewlyCreated && HasHotJournal(databasePath);

        if (!isNewlyCreated)
        {
            // Verify first through a read-only connection. A foreign or forged
            // file is rejected before SQLite can create a sidecar. A hot journal
            // is the exception a read-only open cannot handle, so identify the
            // file through an immutable read first: that ignores the journal and
            // never recovers (writes to) a foreign file.
            if (hasHotJournal)
            {
                await VerifyExistingDatabaseImmutableAsync(databasePath, cancellationToken);
            }
            else
            {
                await VerifyExistingDatabaseReadOnlyAsync(databasePath, cancellationToken);
            }
        }

        // Open the target database directly rather than through the shared
        // locator so callers can keep the locator empty until verification,
        // migration, and seeding have all succeeded.
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(databasePath),
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
        }.ToString();

        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(connectionString)
            .Options;

        await using InventoryDbContext context = new(options);

        bool databaseHasContent = !isNewlyCreated && HasAnyContent(databasePath);

        IReadOnlyList<string> pendingMigrations =
            (await context.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();

        if (pendingMigrations.Count > 0 && databaseHasContent)
        {
            await DatabaseBackup.CopyAsync(databasePath, cancellationToken);
        }

        await context.Database.MigrateAsync(cancellationToken);

        // One writer model: WAL is set once per opened database.
        await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;", cancellationToken);

        await new DatabaseSeeder(context, _timeProvider, _profileCatalog)
            .EnsureSeededAsync(defaultProfileKey, cancellationToken);

        await VerifyReservedStructureAsync(context, cancellationToken);
    }

    private static async Task VerifyExistingDatabaseReadOnlyAsync(
        string databasePath,
        CancellationToken cancellationToken)
    {
        string connectionString = SqliteConnectionStrings.ReadOnly(databasePath);

        await VerifyDatabaseIdentityAsync(connectionString, cancellationToken);
    }

    /// <summary>
    /// Identifies a database without letting SQLite recover a hot journal or
    /// create a sidecar. <c>immutable=1</c> reads the main file only and treats
    /// it as unchanging, so a foreign file is left byte-for-byte untouched.
    /// </summary>
    private static async Task VerifyExistingDatabaseImmutableAsync(
        string databasePath,
        CancellationToken cancellationToken)
    {
        string connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = new Uri(Path.GetFullPath(databasePath)).AbsoluteUri + "?immutable=1",
            Mode = SqliteOpenMode.ReadOnly,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();

        await VerifyDatabaseIdentityAsync(connectionString, cancellationToken);
    }

    private static async Task VerifyDatabaseIdentityAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(connectionString)
            .Options;

        await using InventoryDbContext context = new(options);

        IReadOnlyList<string> appliedMigrations =
            await InventoryDatabaseSchema.ReadAppliedMigrationsAsync(context, cancellationToken);
        InventoryDatabaseSchema.EnsureCanOpen(
            appliedMigrations,
            InventoryDatabaseSchema.GetKnownMigrations(context));
    }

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
        catch (UnauthorizedAccessException)
        {
            // Treat an unreadable journal as absent here; the open itself will
            // report the real access failure.
            return false;
        }
    }

    private static bool HasAnyContent(string databasePath)
    {
        long totalBytes = 0;

        foreach (string path in new[]
                 {
                     databasePath,
                     databasePath + "-wal",
                     databasePath + "-journal",
                     databasePath + "-shm",
                 })
        {
            if (File.Exists(path))
            {
                totalBytes += new FileInfo(path).Length;
            }
        }

        return totalBytes > 0;
    }

    private static async Task VerifyReservedStructureAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        var root = await context.Containers
            .AsNoTracking()
            .Where(container => container.Id == ReservedContainers.RootId)
            .Select(container => new { container.ParentContainerId, container.ContainerTypeId })
            .SingleOrDefaultAsync(cancellationToken);

        if (root is null ||
            root.ParentContainerId is not null ||
            root.ContainerTypeId != ReservedContainerTypes.RootId)
        {
            throw new InvalidOperationException(
                "The inventory database structure is invalid: Root is missing, has a parent, " +
                "or uses the wrong container type. Restore the database from a backup.");
        }

        var rootChildren = await context.Containers
            .AsNoTracking()
            .Where(container => container.ParentContainerId == ReservedContainers.RootId)
            .Select(container => new { container.Id, container.ContainerTypeId })
            .ToListAsync(cancellationToken);

        var main = rootChildren.SingleOrDefault(child => child.Id == ReservedContainers.MainId);
        var unallocated = rootChildren.SingleOrDefault(child => child.Id == ReservedContainers.UnallocatedId);

        bool valid =
            rootChildren.Count == 2 &&
            main is not null &&
            unallocated is not null &&
            unallocated.ContainerTypeId == ReservedContainerTypes.UnallocatedId;

        if (!valid)
        {
            throw new InvalidOperationException(
                "The inventory database structure is invalid: Root must have exactly the main container " +
                "and Unallocated as its children, and Unallocated must use its reserved type. " +
                "Restore the database from a backup.");
        }
    }
}
