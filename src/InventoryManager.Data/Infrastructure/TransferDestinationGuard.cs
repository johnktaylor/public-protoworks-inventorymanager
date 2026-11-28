using System.Text.RegularExpressions;
using InventoryManager.Core.Domain;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Rejects transfer destinations that would overwrite application data. This is
/// a mistake guard, not a sandbox: the user can still choose any other file.
/// Shared by the desktop export service and the attachment save-as workflow so
/// both paths reject the same protected files.
/// </summary>
public static class TransferDestinationGuard
{
    private static readonly string[] DatabaseExtensions = [".db", ".sqlite", ".sqlite3"];

    /// <summary>
    /// A sidecar of a database: <c>other.db-wal</c>, <c>other.sqlite3-shm</c>,
    /// and so on. Overwriting one corrupts the database it belongs to.
    /// </summary>
    private static readonly Regex DatabaseSidecarPattern = new(
        @"^.*\.(db|sqlite|sqlite3)-(wal|shm|journal)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    /// <summary>
    /// Refuses the settings file, the active or recent databases and their
    /// sidecars, a backup of any database, and an existing database file or
    /// database sidecar. A directory is never a valid destination.
    /// </summary>
    /// <remarks>
    /// A destination that merely ends in a database extension is allowed while
    /// the file does not exist, so an attachment may be called <c>notes.db</c>.
    /// Once such a file exists it is treated as a database and refused.
    /// </remarks>
    public static void EnsureSafeAttachmentDestination(
        string destinationPath,
        string? activeDatabasePath,
        IEnumerable<string>? knownDatabasePaths = null) =>
        EnsureSafeFileDestination(
            destinationPath,
            activeDatabasePath,
            knownDatabasePaths,
            "an attachment destination");

    /// <summary>
    /// The export form of <see cref="EnsureSafeAttachmentDestination"/>: a JSON
    /// Lines export may not replace application data either.
    /// </summary>
    public static void EnsureSafeExportDestination(
        string destinationPath,
        string? activeDatabasePath,
        IEnumerable<string>? knownDatabasePaths = null) =>
        EnsureSafeFileDestination(
            destinationPath,
            activeDatabasePath,
            knownDatabasePaths,
            "an export destination");

    /// <summary>True for a file name that looks like an Inventory Manager database.</summary>
    public static bool HasDatabaseExtension(string path) =>
        DatabaseExtensions.Contains(
            Path.GetExtension(path),
            StringComparer.OrdinalIgnoreCase);

    private static void EnsureSafeFileDestination(
        string destinationPath,
        string? activeDatabasePath,
        IEnumerable<string>? knownDatabasePaths,
        string purpose)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string fullPath = Path.GetFullPath(destinationPath);

        if (Directory.Exists(fullPath))
        {
            throw new InventoryRuleException("Choose a file name, not a directory.");
        }

        if (PathIdentity.IsSameFile(fullPath, InventoryManagerPaths.SettingsPath))
        {
            throw new InventoryRuleException(
                $"The application settings file cannot be {purpose}.");
        }

        List<string> protectedDatabases = [];

        if (!string.IsNullOrWhiteSpace(activeDatabasePath))
        {
            protectedDatabases.Add(Path.GetFullPath(activeDatabasePath));
        }

        foreach (string databasePath in knownDatabasePaths ?? [])
        {
            if (!string.IsNullOrWhiteSpace(databasePath))
            {
                protectedDatabases.Add(Path.GetFullPath(databasePath));
            }
        }

        foreach (string databasePath in protectedDatabases.Distinct(PathComparer))
        {
            bool isActive = !string.IsNullOrWhiteSpace(activeDatabasePath) &&
                            PathIdentity.IsSameFile(databasePath, activeDatabasePath);

            foreach (string protectedPath in new[]
                     {
                         databasePath,
                         databasePath + "-wal",
                         databasePath + "-shm",
                         databasePath + "-journal",
                     })
            {
                if (PathIdentity.IsSameFile(fullPath, protectedPath))
                {
                    throw new InventoryRuleException(
                        isActive
                            ? "Choose a different location. The selected file belongs to the active inventory database."
                            : "Choose a different location. The selected file belongs to an inventory database.");
                }
            }

            if (IsBackupOf(fullPath, databasePath))
            {
                throw new InventoryRuleException(
                    isActive
                        ? "Choose a different location. A backup of the active database cannot be used here."
                        : "Choose a different location. A backup of an inventory database cannot be used here.");
            }
        }

        // Judge the names of an existing file by the file it really is, so a
        // Windows 8.3 alias, a symlinked directory, or a trailing-space alias is
        // not allowed through under a harmless-looking name.
        string canonicalLeaf = GetCanonicalLeaf(fullPath);

        // A backup of a database that is not in the known-path list is still a
        // database snapshot, so its name alone is enough to refuse it.
        if (IsBackupName(canonicalLeaf))
        {
            throw new InventoryRuleException(
                "Choose a different location. A backup of an inventory database cannot be used here.");
        }

        if (IsExistingDatabaseFile(fullPath, canonicalLeaf))
        {
            throw new InventoryRuleException(
                "Choose a different location. An inventory database file cannot be used here.");
        }
    }

    /// <summary>
    /// The leaf of the path the file system actually resolves to. For an existing
    /// file this expands a Windows 8.3 short name and resolves symlinked
    /// directories; for a new file it is just the normalised name.
    /// </summary>
    private static string GetCanonicalLeaf(string fullPath) =>
        Path.GetFileName(PathIdentity.Canonicalize(fullPath));

    private static bool IsBackupOf(string candidatePath, string databasePath)
    {
        string prefix = databasePath + ".bak-";

        return candidatePath.StartsWith(prefix, BackupNameComparison);
    }

    private static bool IsBackupName(string leaf)
    {
        int markerIndex = leaf.IndexOf(".bak-", BackupNameComparison);

        if (markerIndex < 0)
        {
            return false;
        }

        string databaseName = leaf[..markerIndex].TrimEnd(' ', '.');
        return HasDatabaseExtension(databaseName);
    }

    /// <summary>
    /// True for an existing file that is a database or one of its sidecars,
    /// including the Windows aliases that resolve to the same file: trailing
    /// spaces or dots and an alternate data stream such as
    /// <c>other.db::$DATA</c>.
    /// </summary>
    private static bool IsExistingDatabaseFile(string fullPath, string canonicalLeaf)
    {
        if (OperatingSystem.IsWindows())
        {
            int streamSeparator = canonicalLeaf.IndexOf(':');

            if (streamSeparator >= 0)
            {
                // Writing to "other.db:stream" writes into other.db (or creates
                // it), so the part before the colon is the file that would be
                // touched. The colon is only a stream separator on Windows; on
                // Linux and macOS it is an ordinary file-name character.
                string streamBase = canonicalLeaf[..streamSeparator].TrimEnd(' ', '.');
                return IsDatabaseOrSidecarName(streamBase);
            }
        }

        // Windows ignores trailing spaces and dots, so "other.db " aliases
        // other.db. On Linux and macOS it is a different, ordinary file, and the
        // existence check below decides.
        return File.Exists(fullPath) &&
               IsDatabaseOrSidecarName(canonicalLeaf.TrimEnd(' ', '.'));
    }

    private static bool IsDatabaseOrSidecarName(string leaf) =>
        HasDatabaseExtension(leaf) || DatabaseSidecarPattern.IsMatch(leaf);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// A backup name is case-insensitive on Windows and macOS, whose default
    /// volumes ignore case; Linux stays ordinal.
    /// </summary>
    private static StringComparison BackupNameComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
}
