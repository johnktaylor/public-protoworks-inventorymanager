using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Owns the active database file. The workspace applies pending migrations and
/// backs up first when needed. Contexts are created per unit of work, so
/// switching clears the active path rather than holding state that could leak
/// between databases.
/// </summary>
public interface IInventoryWorkspace
{
    string? CurrentDatabasePath { get; }

    /// <summary>
    /// <c>%LocalAppData%/InventoryManager/inventory.db</c>. Never the current working
    /// directory.
    /// </summary>
    string GetDefaultDatabasePath();

    Task<WorkspaceSettings> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task SaveThemeAsync(ThemePreference theme, CancellationToken cancellationToken = default);

    Task SaveZoomAsync(
        double treeZoom,
        double detailZoom,
        CancellationToken cancellationToken = default);

    /// <summary>Persists only the embedded web server configuration.</summary>
    Task SaveServerAsync(
        ServerSettings server,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// The migrations applied to the active database, ordered by id. Read-only
    /// hosts use this instead of opening their own data access.
    /// </summary>
    Task<IReadOnlyList<string>> GetAppliedMigrationsAsync(CancellationToken cancellationToken = default);

    /// <summary>Opens an existing database; missing files are an error.</summary>
    /// <param name="databasePath">The database file to open.</param>
    /// <param name="cancellationToken">Cancels the open.</param>
    /// <param name="remember">
    /// When true, update the last-opened path and recent list. Headless hosts pass
    /// false so they never write application settings.
    /// </param>
    /// <param name="readOnly">
    /// When true, the connection can only read. Pending migrations, seeding, WAL,
    /// and backups are skipped, and a database that still needs a migration is
    /// rejected instead of being upgraded in place.
    /// </param>
    Task OpenAsync(
        string databasePath,
        CancellationToken cancellationToken = default,
        bool remember = true,
        bool readOnly = false);

    /// <summary>Creates a new database at a path that must not already exist.</summary>
    Task CreateAsync(string databasePath, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a new database at a path that must not already exist and persists
    /// the chosen default inventory profile key.
    /// </summary>
    Task CreateAsync(
        string databasePath,
        string? defaultProfileKey,
        CancellationToken cancellationToken = default) =>
        CreateAsync(databasePath, cancellationToken);

    Task CloseAsync();
}
