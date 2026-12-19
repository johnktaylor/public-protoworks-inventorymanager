using System.Diagnostics.CodeAnalysis;
using System.Text.RegularExpressions;
using InventoryManager.Core.Domain;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Rejects transfer destinations that would overwrite application data. This is
/// a mistake guard, not a sandbox: the user can still choose any other file.
/// Shared by the desktop export service, database backup service, and the
/// attachment save-as workflow so all paths enforce consistent protections.
/// </summary>
public static partial class TransferDestinationGuard
{
    private static readonly string[] DatabaseExtensions = [".db", ".sqlite", ".sqlite3"];

    /// <summary>
    /// A sidecar of a database: <c>other.db-wal</c>, <c>other.sqlite3-shm</c>,
    /// and so on. Overwriting one corrupts the database it belongs to.
    /// </summary>
    [GeneratedRegex(@"^.*\.(db|sqlite|sqlite3)-(wal|shm|journal)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex DatabaseSidecarPattern();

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

    /// <summary>
    /// Validates a user-selected database backup destination. Unlike export and
    /// attachment destinations, creating a new <c>.db</c>/<c>.sqlite</c>/<c>.sqlite3</c>
    /// file or replacing an existing non-protected, non-live backup copy is
    /// allowed. Symlinks/reparse points, Windows alternate data streams,
    /// settings, protected databases and their sidecars, sidecar filenames,
    /// automatic <c>.bak-*</c> names, and existing databases with live sidecars
    /// are all refused.
    /// </summary>
    public static void EnsureSafeBackupDestination(
        string destinationPath,
        string? activeDatabasePath,
        IEnumerable<string>? knownDatabasePaths = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);

        string fullPath = Path.GetFullPath(destinationPath);

        if (Path.EndsInDirectorySeparator(fullPath))
        {
            throw new InventoryRuleException("Choose a file name, not a directory.");
        }

        string rawLeaf = Path.GetFileName(fullPath);

        if (string.IsNullOrEmpty(rawLeaf))
        {
            throw new InventoryRuleException("Choose a file name, not a directory.");
        }

        if (OperatingSystem.IsWindows() && rawLeaf.Contains(':', StringComparison.Ordinal))
        {
            throw new InventoryRuleException(
                "Choose a plain file name without an alternate data stream.");
        }

        if (IsSymlinkOrReparsePoint(fullPath))
        {
            throw new InventoryRuleException(
                "Choose a different location. Symbolic links and reparse points cannot be used as backup destinations.");
        }

        if (Directory.Exists(fullPath))
        {
            throw new InventoryRuleException("Choose a file name, not a directory.");
        }

        EnsureParentDirectoriesAreNotSymlinks(fullPath);

        string canonicalPath = PathIdentity.Canonicalize(fullPath);
        string canonicalLeaf = Path.GetFileName(canonicalPath);

        if (OperatingSystem.IsWindows() && canonicalLeaf.Contains(':', StringComparison.Ordinal))
        {
            throw new InventoryRuleException(
                "Choose a plain file name without an alternate data stream.");
        }

        EnsureNotProtectedApplicationTarget(
            fullPath,
            canonicalPath,
            activeDatabasePath,
            knownDatabasePaths,
            "a backup destination");

        if (IsBackupName(rawLeaf) || IsBackupName(canonicalLeaf))
        {
            throw new InventoryRuleException(
                "Choose a different location. A backup of an inventory database cannot be used here.");
        }

        if (IsDatabaseSidecarName(rawLeaf) || IsDatabaseSidecarName(canonicalLeaf))
        {
            throw new InventoryRuleException(
                "Choose a different location. A database sidecar filename cannot be used as a backup destination.");
        }

        bool destinationExists = File.Exists(fullPath) || File.Exists(canonicalPath);
        bool looksLikeDatabase =
            HasDatabaseExtension(rawLeaf.TrimEnd(' ', '.')) ||
            HasDatabaseExtension(canonicalLeaf.TrimEnd(' ', '.'));

        if (destinationExists &&
            looksLikeDatabase &&
            HasLiveSidecarsForExistingDatabase(fullPath, canonicalPath))
        {
            throw new InventoryRuleException(
                "Choose a different location. The selected database file appears to be in use (sidecar files are present).");
        }
    }

    /// <summary>True for a file name that looks like an Inventory Manager database.</summary>
    public static bool HasDatabaseExtension(string path) =>
        DatabaseExtensions.Contains(
            Path.GetExtension(path),
            StringComparer.OrdinalIgnoreCase);

    internal static bool IsSymlinkOrReparsePoint(string path)
    {
        FileInfo fileInfo = new(path);
        if (fileInfo.LinkTarget is not null)
        {
            return true;
        }

        DirectoryInfo dirInfo = new(path);
        if (dirInfo.LinkTarget is not null)
        {
            return true;
        }

        if (!Path.Exists(path))
        {
            return false;
        }

        try
        {
            FileAttributes attributes = File.GetAttributes(path);
            return attributes != (FileAttributes)(-1) &&
                   (attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    internal static bool HasLiveSidecarsForExistingDatabase(string path) =>
        HasLiveSidecarsForExistingDatabase(path, PathIdentity.Canonicalize(path));

    private static bool HasLiveSidecarsForExistingDatabase(string fullPath, string canonicalPath) =>
        HasLiveSidecars(fullPath) ||
        (!string.Equals(fullPath, canonicalPath, BackupNameComparison) && HasLiveSidecars(canonicalPath));

    private static bool HasLiveSidecars(string databasePath)
    {
        if (File.Exists(databasePath + "-wal") || File.Exists(databasePath + "-shm"))
        {
            return true;
        }

        try
        {
            FileInfo journal = new(databasePath + "-journal");
            return journal.Exists && journal.Length > 0;
        }
        catch (IOException)
        {
            return false;
        }
    }

    [SuppressMessage(
        "Security",
        "S5443:Using publicly writable directories is security-sensitive",
        Justification = "Checks ancestor paths only to allow macOS OS-owned root symlinks (/var -> private/var, /tmp -> private/tmp); no files or directories are created or written here.")]
    private static void EnsureParentDirectoriesAreNotSymlinks(string fullPath)
    {
        string? directory = Path.GetDirectoryName(fullPath);

        while (!string.IsNullOrEmpty(directory))
        {
            // On macOS, /var and /tmp are OS-owned root symlinks (/var -> private/var,
            // /tmp -> private/tmp) that standard temp paths traverse.
            if (OperatingSystem.IsMacOS() &&
                (string.Equals(directory, "/var", StringComparison.Ordinal) ||
                 string.Equals(directory, "/tmp", StringComparison.Ordinal)))
            {
                break;
            }

            if (IsSymlinkOrReparsePoint(directory))
            {
                throw new InventoryRuleException(
                    "Choose a different location. Symbolic links and reparse points cannot be used as backup destinations.");
            }

            string? parent = Path.GetDirectoryName(directory);
            if (string.Equals(parent, directory, StringComparison.Ordinal))
            {
                break;
            }

            directory = parent;
        }
    }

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

        EnsureNotProtectedApplicationTarget(
            fullPath,
            canonicalPath: null,
            activeDatabasePath,
            knownDatabasePaths,
            purpose);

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

    private static void EnsureNotProtectedApplicationTarget(
        string fullPath,
        string? canonicalPath,
        string? activeDatabasePath,
        IEnumerable<string>? knownDatabasePaths,
        string purpose)
    {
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

            if (IsBackupOf(fullPath, databasePath) ||
                (canonicalPath is not null && IsBackupOf(canonicalPath, databasePath)))
            {
                throw new InventoryRuleException(
                    isActive
                        ? "Choose a different location. A backup of the active database cannot be used here."
                        : "Choose a different location. A backup of an inventory database cannot be used here.");
            }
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

    private static bool IsDatabaseSidecarName(string leaf) =>
        DatabaseSidecarPattern().IsMatch(leaf.TrimEnd(' ', '.'));

    private static bool IsDatabaseOrSidecarName(string leaf) =>
        HasDatabaseExtension(leaf) || DatabaseSidecarPattern().IsMatch(leaf);

    private static StringComparer PathComparer =>
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>
    /// A backup name is case-insensitive on Windows and macOS, whose default
    /// volumes ignore case; Linux stays ordinal.
    /// </summary>
    private static StringComparison BackupNameComparison =>
        OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
}
