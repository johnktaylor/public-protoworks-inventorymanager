using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text.RegularExpressions;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Owns the private staging directory used for external-database copies. The
/// root is per-user, must not be a symlink/junction, and must be owned by the
/// current user before it is created, read, or cleaned.
/// </summary>
internal static partial class ImportStaging
{
    private const UnixFileMode PrivateDirectoryMode =
        UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;

    [GeneratedRegex("^[0-9a-f]{32}\\z", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ChildNamePattern();

    public static string GetRoot() =>
        Path.Combine(Path.GetTempPath(), $"InventoryManager-import-{GetUserToken()}");

    public static bool TryCreateDirectory(out string directory)
    {
        directory = string.Empty;
        string root = GetRoot();

        if (!EnsureRoot(root))
        {
            return false;
        }

        string candidate = Path.Combine(root, Guid.NewGuid().ToString("N"));

        try
        {
            if (OperatingSystem.IsWindows())
            {
                Directory.CreateDirectory(candidate);
            }
            else
            {
                Directory.CreateDirectory(candidate, PrivateDirectoryMode);
            }

            directory = candidate;
            return IsSafeDirectory(candidate);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public static bool TryValidateRoot(string root) => EnsureRoot(root);

    public static bool IsValidChildName(string name) => ChildNamePattern().IsMatch(name);

    public static bool IsSafeChildDirectory(string path) => IsSafeDirectory(path);

    private static bool EnsureRoot(string root)
    {
        try
        {
            // Check the link before creating: creating through a dangling
            // symlink would otherwise create the target outside the temp root.
            DirectoryInfo info = new(root);

            if (info.LinkTarget is not null)
            {
                return false;
            }

            if (!Directory.Exists(root))
            {
                if (OperatingSystem.IsWindows())
                {
                    Directory.CreateDirectory(root);
                }
                else
                {
                    Directory.CreateDirectory(root, PrivateDirectoryMode);
                }
            }

            if (!IsSafeDirectory(root) || !IsOwnedByCurrentUser(root))
            {
                return false;
            }

            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(root, PrivateDirectoryMode);
            }

            return true;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static bool IsSafeDirectory(string path)
    {
        try
        {
            if (!Directory.Exists(path))
            {
                return false;
            }

            FileAttributes attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReparsePoint) != 0)
            {
                return false;
            }

            return new DirectoryInfo(path).LinkTarget is null;
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>
    /// True only when <paramref name="path"/> exists and its owner is the current
    /// user. Anything unverifiable (a missing path, a denied handle) is rejected,
    /// so callers fail closed. Shared by the import staging root and the database
    /// initialisation lock, which both live under the temporary directory.
    /// </summary>
    internal static bool IsOwnedByCurrentUser(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                DirectorySecurity security = new DirectoryInfo(path)
                    .GetAccessControl(AccessControlSections.Owner);
                IdentityReference? owner = security.GetOwner(typeof(SecurityIdentifier));
                SecurityIdentifier? current = WindowsIdentity.GetCurrent().User;
                return owner is not null &&
                       current is not null &&
                       string.Equals(owner.Value, current.Value, StringComparison.OrdinalIgnoreCase);
            }

            return TryGetUnixOwner(path, out uint ownerId) && ownerId == GetEffectiveUserId();
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string GetUserToken()
    {
        if (OperatingSystem.IsWindows())
        {
            try
            {
                string? sid = WindowsIdentity.GetCurrent().User?.Value;
                if (!string.IsNullOrWhiteSpace(sid))
                {
                    return sid.Replace('\\', '_');
                }
            }
            catch (Exception)
            {
                // Fall through to a stable per-user fallback.
            }
        }
        else if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            return GetEffectiveUserId().ToString(CultureInfo.InvariantCulture);
        }

        return Environment.UserName
            .Select(character => char.IsLetterOrDigit(character) ? character : '_')
            .Aggregate(new System.Text.StringBuilder(), (builder, character) => builder.Append(character))
            .ToString();
    }

    private static bool TryGetUnixOwner(string path, out uint ownerId)
    {
        ownerId = 0;

        // A 32-bit or unknown layout is not safe to read; callers fail closed.
        if (!UnixStatLayout.TryGet(out UnixStatOffsets offsets))
        {
            return false;
        }

        byte[] buffer = new byte[512];

        int result = OperatingSystem.IsMacOS()
            ? StatMacInode64(path, buffer)
            : Stat(path, buffer);

        if (result != 0)
        {
            return false;
        }

        ownerId = UnixStatLayout.ReadUserId(buffer, offsets);
        return true;
    }

    private static uint GetEffectiveUserId() => GetEuid();

    [LibraryImport("libc", EntryPoint = "geteuid")]
    private static partial uint GetEuid();

    [LibraryImport("libc", EntryPoint = "stat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Stat(string path, [Out] byte[] buffer);

    [LibraryImport("libc", EntryPoint = "stat$INODE64", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int StatMacInode64(string path, [Out] byte[] buffer);
}
