using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Recognises two paths that name the same on-disk file. It compares real file
/// identity (volume serial plus file index on Windows, device plus inode on
/// Linux/macOS) when both paths exist, and otherwise compares a canonical path
/// with every symlinked component resolved. Windows final-path resolution also
/// expands 8.3 names and drive aliases.
/// </summary>
/// <remarks>
/// Hard links are detected when the platform exposes file identity. If identity
/// lookup is unavailable, the fallback is a path comparison and a hard-link alias
/// can still go unrecognised; see docs/using-the-app.md.
/// </remarks>
public static partial class PathIdentity
{
    private const uint FileNameNormalized = 0x0;

    // S_IFMT mask and S_IFREG value from the POSIX stat layout.
    private const uint FileTypeMask = 0xF000;
    private const uint RegularFileType = 0x8000;

    /// <summary>
    /// True when the path names an existing regular file. Directories, device
    /// paths, symbolic links to them, and special files such as FIFOs are
    /// rejected, so a transfer target is never a streaming or device endpoint.
    /// </summary>
    public static bool IsRegularFile(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (!File.Exists(path))
                {
                    return false;
                }

                FileAttributes attributes = File.GetAttributes(path);

                return (attributes & FileAttributes.Directory) == 0 &&
                       (attributes & FileAttributes.Device) == 0;
            }

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                if (TryGetUnixFileType(path, out uint fileType))
                {
                    return fileType == RegularFileType;
                }

                // A layout this build does not know still gets the portable check.
                return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.Directory) == 0;
            }

            return File.Exists(path) && (File.GetAttributes(path) & FileAttributes.Directory) == 0;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool TryGetUnixFileType(string path, out uint fileType)
    {
        fileType = 0;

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

        fileType = UnixStatLayout.ReadMode(buffer, offsets) & FileTypeMask;
        return true;
    }

    public static bool IsSameFile(string firstPath, string secondPath)
    {
        if (string.IsNullOrWhiteSpace(firstPath) || string.IsNullOrWhiteSpace(secondPath))
        {
            return false;
        }

        string firstFull = Path.GetFullPath(firstPath);
        string secondFull = Path.GetFullPath(secondPath);

        if (TryGetFileIdentity(firstFull, out FileIdentity firstIdentity) &&
            TryGetFileIdentity(secondFull, out FileIdentity secondIdentity))
        {
            return firstIdentity == secondIdentity;
        }

        // Windows paths are case-insensitive. On macOS, existing files are
        // compared by identity above; a non-existing destination must not be
        // collapsed with a differently-cased file on a case-sensitive volume.
        StringComparer fallbackComparer = OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

        try
        {
            return fallbackComparer.Equals(
                Canonicalize(firstFull),
                Canonicalize(secondFull));
        }
        catch (Exception)
        {
            // A broken symlink chain or an unavailable path API still falls
            // back to the normalised absolute paths.
            return fallbackComparer.Equals(firstFull, secondFull);
        }
    }

    public static string Canonicalize(string path)
    {
        string fullPath = Path.GetFullPath(path);

        if (OperatingSystem.IsWindows() && TryGetWindowsFinalPath(fullPath, out string finalPath))
        {
            return finalPath;
        }

        return ResolveComponents(fullPath);
    }

    private static bool TryGetFileIdentity(string path, out FileIdentity identity)
    {
        identity = default;

        try
        {
            if (OperatingSystem.IsWindows())
            {
                return TryGetWindowsIdentity(path, out identity);
            }

            if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
            {
                return TryGetUnixIdentity(path, out identity);
            }
        }
        catch (Exception)
        {
            // Missing, locked, or an unavailable platform API; the canonical
            // path fallback will decide.
            return false;
        }

        return false;
    }

    private static bool TryGetWindowsIdentity(string path, out FileIdentity identity)
    {
        identity = default;

        using SafeFileHandle handle = File.OpenHandle(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);

        if (!GetFileInformationByHandle(handle, out ByHandleFileInformation information))
        {
            return false;
        }

        identity = new FileIdentity(
            information.VolumeSerialNumber,
            ((ulong)information.FileIndexHigh << 32) | information.FileIndexLow);

        return true;
    }

    private static bool TryGetUnixIdentity(string path, out FileIdentity identity)
    {
        identity = default;

        if (!UnixStatLayout.TryGet(out UnixStatOffsets offsets))
        {
            return false;
        }

        byte[] buffer = new byte[512];

        // macOS needs the modern 64-bit-inode entry point; the legacy stat
        // layout is not safe to assume on every macOS release.
        int result = OperatingSystem.IsMacOS()
            ? StatMacInode64(path, buffer)
            : Stat(path, buffer);

        if (result != 0)
        {
            return false;
        }

        identity = new FileIdentity(
            UnixStatLayout.ReadDevice(buffer, offsets),
            UnixStatLayout.ReadInode(buffer, offsets));
        return true;
    }

    private static bool TryGetWindowsFinalPath(string path, out string finalPath)
    {
        finalPath = string.Empty;

        try
        {
            using SafeFileHandle handle = File.OpenHandle(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);

            StringBuilder buffer = new(2048);
            uint length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, FileNameNormalized);

            if (length == 0 || length >= buffer.Capacity)
            {
                return false;
            }

            string value = buffer.ToString();

            if (value.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
            {
                value = @"\\" + value[8..];
            }
            else if (value.StartsWith(@"\\?\", StringComparison.OrdinalIgnoreCase))
            {
                value = value[4..];
            }

            finalPath = Path.GetFullPath(value);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    private static string ResolveComponents(string fullPath)
    {
        string? root = Path.GetPathRoot(fullPath);

        if (string.IsNullOrEmpty(root))
        {
            return fullPath;
        }

        string current = root;
        string remainder = fullPath[root.Length..];
        string[] parts = remainder.Split(
            [Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar],
            StringSplitOptions.RemoveEmptyEntries);

        foreach (string part in parts)
        {
            string next = Path.Combine(current, part);

            if (File.Exists(next) || Directory.Exists(next))
            {
                FileSystemInfo info = Directory.Exists(next)
                    ? new DirectoryInfo(next)
                    : new FileInfo(next);
                FileSystemInfo? target = info.ResolveLinkTarget(returnFinalTarget: true);

                if (target is not null)
                {
                    next = Path.GetFullPath(target.FullName);
                }
            }

            current = next;
        }

        return current;
    }

    private readonly record struct FileIdentity(ulong Volume, ulong Index);

    [StructLayout(LayoutKind.Sequential)]
    private struct ByHandleFileInformation
    {
        public uint FileAttributes;
        public uint CreationTimeLow;
        public uint CreationTimeHigh;
        public uint LastAccessTimeLow;
        public uint LastAccessTimeHigh;
        public uint LastWriteTimeLow;
        public uint LastWriteTimeHigh;
        public uint VolumeSerialNumber;
        public uint FileSizeHigh;
        public uint FileSizeLow;
        public uint NumberOfLinks;
        public uint FileIndexHigh;
        public uint FileIndexLow;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetFileInformationByHandle(
        SafeFileHandle handle,
        out ByHandleFileInformation information);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetFinalPathNameByHandle(
        SafeFileHandle handle,
        [Out] StringBuilder path,
        uint pathLength,
        uint flags);

    [LibraryImport("libc", EntryPoint = "stat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Stat(string path, [Out] byte[] buffer);

    [LibraryImport("libc", EntryPoint = "stat$INODE64", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int StatMacInode64(string path, [Out] byte[] buffer);
}
