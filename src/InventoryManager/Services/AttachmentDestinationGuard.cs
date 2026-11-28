using InventoryManager.Core.Domain;
using InventoryManager.Data.Infrastructure;

namespace InventoryManager.Services;

/// <summary>
/// Rejects attachment save destinations that would overwrite application data.
/// This is a mistake guard for the desktop workflow, not a sandbox: the user can
/// still save anywhere else the file picker allows.
/// </summary>
public static class AttachmentDestinationGuard
{
    /// <summary>
    /// Refuses the settings file, the active or recent databases and their
    /// sidecars, a backup of any database, and an existing database file. A new
    /// path that merely ends in a database extension is allowed, so an
    /// attachment may be called <c>notes.db</c>. A directory is never a valid
    /// destination.
    /// </summary>
    public static void EnsureSafe(
        string destinationPath,
        string? activeDatabasePath,
        IEnumerable<string>? knownDatabasePaths = null) =>
        TransferDestinationGuard.EnsureSafeAttachmentDestination(
            destinationPath,
            activeDatabasePath,
            knownDatabasePaths);
}
