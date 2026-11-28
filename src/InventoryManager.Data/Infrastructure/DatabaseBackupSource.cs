namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Describes where a database being copied came from, because the two cases
/// need different read-only open modes.
/// </summary>
public enum DatabaseBackupSource
{
    /// <summary>
    /// A database this application owns, such as the target of an import or a
    /// database about to be migrated. It is opened with a plain read-only
    /// connection, which lets SQLite recover a hot journal instead of trusting
    /// an <c>immutable=1</c> promise that is not true for a live file.
    /// </summary>
    OwnedDatabase,

    /// <summary>
    /// A file chosen by the user, such as another Inventory Manager database
    /// offered for import. It is opened without creating sidecars and is never
    /// repaired.
    /// </summary>
    ExternalSource,
}
