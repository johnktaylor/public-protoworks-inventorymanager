using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using InventoryManager.Core.Errors;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Serialises database initialisation across processes. Two processes can both
/// observe pending migrations and race to apply them; an exclusive file lock
/// keyed by the database's canonical path makes one wait for the other. The lock
/// file lives under the user's temporary directory and is never deleted, because
/// unlinking a lock file while another process holds it would break exclusion on
/// Unix. The handle, not the file's contents, carries the lock.
/// </summary>
internal sealed class DatabaseInitializationLock : IDisposable
{
    private const string ContentionMessage =
        "Another process is opening this inventory database. Try again in a moment.";

    private const string UnsafeLockMessage =
        "The inventory database could not be opened because its lock location is not safe to use.";

    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(50);

    private readonly FileStream _stream;

    private DatabaseInitializationLock(FileStream stream)
    {
        _stream = stream;
    }

    public static async Task<DatabaseInitializationLock> AcquireAsync(
        string databasePath,
        TimeSpan? timeout = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(databasePath);

        TimeSpan waitFor = timeout ?? DefaultTimeout;
        string lockPath = CreateLockPath(databasePath);
        PrepareLockLocation(lockPath);

        var stopwatch = Stopwatch.StartNew();

        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();

            try
            {
                return new DatabaseInitializationLock(
                    new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None));
            }
            catch (IOException exception) when (IsSharingViolation(exception))
            {
                // Another process holds the lock; wait and try again.
            }
            catch (IOException)
            {
                // A missing directory, a full disk, and similar failures are not
                // contention. Report them immediately without exposing the path.
                throw new InventoryFileException(
                    "The inventory database could not be opened because its lock file could not be created.");
            }
            catch (UnauthorizedAccessException)
            {
                // A lock file the current user cannot open must not leave the app
                // waiting for the full timeout.
                throw new InventoryFileException(UnsafeLockMessage);
            }

            if (stopwatch.Elapsed >= waitFor)
            {
                throw new InventoryFileException(ContentionMessage);
            }

            await Task.Delay(PollInterval, cancellationToken);
        }
    }

    public void Dispose() => _stream.Dispose();

    internal static string CreateLockPath(string databasePath)
    {
        string canonical = PathIdentity.Canonicalize(databasePath);

        if (OperatingSystem.IsWindows())
        {
            // Windows paths are case-insensitive, so two casings of one path must
            // map to one lock.
            canonical = canonical.ToUpperInvariant();
        }

        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));

        return Path.Combine(
            Path.GetTempPath(),
            "InventoryManager",
            "locks",
            Convert.ToHexString(hash) + ".lock");
    }

    private static void PrepareLockLocation(string lockPath)
    {
        string? directory = Path.GetDirectoryName(lockPath);

        if (string.IsNullOrEmpty(directory))
        {
            throw new InventoryFileException(UnsafeLockMessage);
        }

        // Validate the existing parent chain before creating anything. Creating
        // through a link or inside a directory another user owns would let the
        // lock be redirected; match ImportStaging and fail closed.
        string? parent = Path.GetDirectoryName(directory);

        if (parent is not null &&
            (IsUnsafeDirectory(parent) ||
             (Directory.Exists(parent) && !ImportStaging.IsOwnedByCurrentUser(parent))))
        {
            throw new InventoryFileException(UnsafeLockMessage);
        }

        try
        {
            Directory.CreateDirectory(directory);

            if (!OperatingSystem.IsWindows())
            {
                // Only the current user may list or replace lock files.
                File.SetUnixFileMode(
                    directory,
                    UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            throw new InventoryFileException(UnsafeLockMessage);
        }

        // A planted directory or link at any level must never be followed: the
        // lock root is checked as well, because redirecting "%TEMP%/InventoryManager"
        // would redirect every lock beneath it. Re-check after creation so a
        // directory swapped in between the two steps is still refused.
        if (IsUnsafeDirectory(directory) ||
            (parent is not null && IsUnsafeDirectory(parent)) ||
            Directory.Exists(lockPath) ||
            IsLink(lockPath))
        {
            throw new InventoryFileException(UnsafeLockMessage);
        }

        // Links are not the only way to redirect the lock: a directory another
        // user created or owns can be replaced or pre-populated under us, so its
        // exclusion means nothing. Both the root and the "locks" directory must
        // belong to the current user.
        if (!ImportStaging.IsOwnedByCurrentUser(directory) ||
            (parent is not null && !ImportStaging.IsOwnedByCurrentUser(parent)))
        {
            throw new InventoryFileException(UnsafeLockMessage);
        }
    }

    /// <summary>A missing directory is fine; a link or reparse point is not.</summary>
    private static bool IsUnsafeDirectory(string directory)
    {
        try
        {
            DirectoryInfo info = new(directory);

            return info.Exists &&
                   (info.LinkTarget is not null ||
                    (info.Attributes & FileAttributes.ReparsePoint) != 0);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // An unreadable directory cannot be verified, so refuse it.
            return true;
        }
    }

    /// <summary>
    /// True when the path is (or will be) a symlink or reparse point. A dangling
    /// link reports <c>Exists == false</c> but still has a target, so checking
    /// existence alone would miss it.
    /// </summary>
    private static bool IsLink(string path)
    {
        try
        {
            FileInfo info = new(path);

            if (info.LinkTarget is not null)
            {
                return true;
            }

            return info.Exists &&
                   (info.Attributes & FileAttributes.ReparsePoint) != 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // An unreadable lock path cannot be verified, so refuse it.
            return true;
        }
    }

    /// <summary>
    /// Windows reports a sharing or lock violation as error 32 or 33. On Unix an
    /// advisory lock conflict surfaces as EAGAIN/EWOULDBLOCK, which .NET keeps in
    /// the low word of the exception's HResult.
    /// </summary>
    private static bool IsSharingViolation(IOException exception)
    {
        int code = exception.HResult & 0xFFFF;

        return OperatingSystem.IsWindows()
            ? code is 32 or 33
            : code is 11 or 35;
    }
}
