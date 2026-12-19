using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Hardens external profile file reads against symbolic links, reparse points,
/// FIFOs, device nodes, and TOCTOU swaps between validation and open.
/// </summary>
internal static partial class ProfileFileGuard
{
    private const uint FileTypeDisk = 1;
    private const uint FileNameNormalized = 0x0;
    private const uint FileAttributeDirectory = 0x10;
    private const uint FileAttributeDevice = 0x40;
    private const uint FileAttributeReparsePoint = 0x400;
    private const int MaxWindowsFinalPathCapacity = 32_768;

    // POSIX S_IFMT mask and file types.
    private const uint UnixFileTypeMask = 0xF000;
    private const uint UnixDirectoryFileType = 0x4000;
    private const uint UnixRegularFileType = 0x8000;
    private const uint UnixSymlinkFileType = 0xA000;

    // Unix open(2) flags.
    private const int UnixOpenReadOnly = 0;
    private const int LinuxOpenNonBlock = 0x0800;
    private const int LinuxOpenNoFollowX64 = 0x20000;
    private const int LinuxOpenNoFollowArm64 = 0x10000;
    private const int LinuxOpenCloExec = 0x80000;
    private const int MacOpenNonBlock = 0x0004;
    private const int MacOpenNoFollow = 0x0100;
    private const int MacOpenCloExec = 0x1000000;

    // macOS fcntl(2) F_GETPATH command.
    private const int MacFcntlGetPath = 50;

    private static bool UseMacInode64 =>
        OperatingSystem.IsMacOS() && RuntimeInformation.ProcessArchitecture == Architecture.X64;

    /// <summary>
    /// Verifies that the profiles directory exists and is not itself a symbolic
    /// link or reparse point, returning its canonical path for containment checks.
    /// </summary>
    public static bool TryValidateDirectory(
        string fullDirectory,
        out string canonicalDirectory,
        out string? error)
    {
        canonicalDirectory = string.Empty;
        error = null;

        string normalizedDirectory = TrimTrailingSeparators(fullDirectory);
        DirectoryInfo directoryInfo = new(normalizedDirectory);
        FileAttributes attributes = directoryInfo.Attributes;
        bool hasAttributes = attributes != (FileAttributes)(-1);

        if (directoryInfo.LinkTarget is not null ||
            (hasAttributes && attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            error = "External profiles directory cannot be a symbolic link or reparse point.";
            return false;
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            if (TryGetUnixLstat(normalizedDirectory, out UnixFileInfo dirStat))
            {
                uint fileType = dirStat.Mode & UnixFileTypeMask;
                if (fileType == UnixSymlinkFileType)
                {
                    error = "External profiles directory cannot be a symbolic link or reparse point.";
                    return false;
                }

                if (fileType != UnixDirectoryFileType)
                {
                    error = "External profiles directory is not a regular directory.";
                    return false;
                }
            }
            else if (directoryInfo.Exists)
            {
                error = "External profiles directory could not be verified as a regular directory.";
                return false;
            }
        }

        if (!directoryInfo.Exists)
        {
            return false;
        }

        canonicalDirectory = CanonicalizeDirectory(normalizedDirectory);
        return true;
    }

    /// <summary>
    /// Verifies that an expected child directory exists, is not a symbolic link
    /// or reparse point, and resolves directly inside <paramref name="canonicalParentDirectory"/>.
    /// </summary>
    public static bool TryValidateSubdirectory(
        string fullDirectory,
        string canonicalParentDirectory,
        string safeName,
        out string canonicalDirectory,
        out string? error)
    {
        if (!TryValidateOptionalSubdirectory(
                fullDirectory,
                canonicalParentDirectory,
                safeName,
                out bool exists,
                out canonicalDirectory,
                out error))
        {
            return false;
        }

        if (!exists)
        {
            error = $"'{safeName}' is not a regular directory and cannot be loaded.";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Verifies an optional child directory (such as a profile's <c>icons/</c>
    /// folder). Returns <c>true</c> with <paramref name="exists"/> set to
    /// <c>false</c> when nothing exists at <paramref name="fullDirectory"/>;
    /// returns <c>false</c> with an error when the path is a file, symlink,
    /// reparse point, or escapes <paramref name="canonicalParentDirectory"/>.
    /// </summary>
    public static bool TryValidateOptionalSubdirectory(
        string fullDirectory,
        string canonicalParentDirectory,
        string safeName,
        out bool exists,
        out string canonicalDirectory,
        out string? error)
    {
        exists = false;
        canonicalDirectory = string.Empty;
        error = null;

        string normalizedDirectory = TrimTrailingSeparators(fullDirectory);

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            if (TryGetUnixLstat(normalizedDirectory, out UnixFileInfo dirStat))
            {
                if ((dirStat.Mode & UnixFileTypeMask) != UnixDirectoryFileType)
                {
                    error = $"'{safeName}' is not a regular directory and cannot be loaded.";
                    return false;
                }
            }
            else if (Directory.Exists(normalizedDirectory) || File.Exists(normalizedDirectory))
            {
                error = $"'{safeName}' could not be verified as a regular directory.";
                return false;
            }
            else
            {
                return true;
            }
        }

        DirectoryInfo directoryInfo = new(normalizedDirectory);
        FileInfo fileInfo = new(normalizedDirectory);
        FileAttributes attributes = directoryInfo.Attributes;
        bool hasAttributes = attributes != (FileAttributes)(-1);

        if (directoryInfo.LinkTarget is not null ||
            fileInfo.LinkTarget is not null ||
            (hasAttributes && attributes.HasFlag(FileAttributes.ReparsePoint)))
        {
            error = $"'{safeName}' is a symbolic link or reparse point and cannot be loaded.";
            return false;
        }

        if (fileInfo.Exists)
        {
            error = $"'{safeName}' is not a directory and cannot be loaded.";
            return false;
        }

        if (!directoryInfo.Exists)
        {
            return true;
        }

        string candidateCanonical = CanonicalizeDirectory(normalizedDirectory);
        string? parent = Path.GetDirectoryName(candidateCanonical);
        StringComparison comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        if (string.IsNullOrEmpty(parent) ||
            !string.Equals(
                TrimTrailingSeparators(parent),
                TrimTrailingSeparators(canonicalParentDirectory),
                comparison))
        {
            error = $"'{safeName}' resolves outside its parent directory and cannot be loaded.";
            return false;
        }

        exists = true;
        canonicalDirectory = candidateCanonical;
        return true;
    }

    /// <summary>
    /// Reads an external profile file only if it is a regular file (not a
    /// symlink, reparse point, FIFO, socket, or device) and fits within
    /// <paramref name="maxBytes"/>. Re-verifies the opened handle to close
    /// TOCTOU races between path inspection and open.
    /// </summary>
    public static string ReadBoundedRegularFile(
        string filePath,
        string canonicalDirectory,
        string safeFileName,
        int maxBytes)
    {
        FileInfo info = new(filePath);

        if (!info.Exists || info.Attributes.HasFlag(FileAttributes.Directory))
        {
            throw new InventoryRuleException($"'{safeFileName}' is not a regular file.");
        }

        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint) || info.LinkTarget is not null)
        {
            throw new InventoryRuleException(
                $"'{safeFileName}' is a symbolic link or reparse point and cannot be loaded.");
        }

        if (info.Attributes.HasFlag(FileAttributes.Device))
        {
            throw new InventoryRuleException($"'{safeFileName}' is a device file and cannot be loaded.");
        }

        UnixFileInfo? preOpenUnixStat = null;
        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            if (!TryGetUnixLstat(filePath, out UnixFileInfo statInfo))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be verified as a regular file.");
            }

            uint fileType = statInfo.Mode & UnixFileTypeMask;
            if (fileType != UnixRegularFileType)
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' is not a regular file and cannot be loaded.");
            }

            preOpenUnixStat = statInfo;
        }

        if (info.Length > maxBytes)
        {
            throw new InventoryRuleException(
                $"'{safeFileName}' exceeds the {maxBytes} byte size limit.");
        }

        using SafeFileHandle handle = OpenRegularFileHandle(filePath, safeFileName, out int? unixFd);

        VerifyOpenedHandle(handle, unixFd, canonicalDirectory, safeFileName, preOpenUnixStat);

        long handleLength = RandomAccess.GetLength(handle);
        if (handleLength > maxBytes)
        {
            throw new InventoryRuleException(
                $"'{safeFileName}' exceeds the {maxBytes} byte size limit.");
        }

        byte[] buffer = new byte[maxBytes + 1];
        int totalRead = 0;

        while (totalRead < buffer.Length)
        {
            int read = RandomAccess.Read(
                handle,
                buffer.AsSpan(totalRead, buffer.Length - totalRead),
                totalRead);
            if (read == 0)
            {
                break;
            }

            totalRead += read;
        }

        if (totalRead > maxBytes)
        {
            throw new InventoryRuleException(
                $"'{safeFileName}' exceeds the {maxBytes} byte size limit.");
        }

        int offset = totalRead >= 3 &&
            buffer[0] == 0xEF &&
            buffer[1] == 0xBB &&
            buffer[2] == 0xBF
            ? 3
            : 0;

        return Encoding.UTF8.GetString(buffer, offset, totalRead - offset);
    }

    private static SafeFileHandle OpenRegularFileHandle(
        string filePath,
        string safeFileName,
        out int? unixFd)
    {
        if (OperatingSystem.IsWindows())
        {
            unixFd = null;
            return File.OpenHandle(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            if (!TryGetUnixOpenFlags(out int flags))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be opened safely on this platform.");
            }

            int fd;
            try
            {
                fd = UnixOpen(filePath, flags);
            }
            catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be opened safely on this platform.");
            }

            if (fd < 0)
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' is not an accessible regular file and cannot be loaded.");
            }

            unixFd = fd;
            return new SafeFileHandle((nint)fd, ownsHandle: true);
        }

        throw new InventoryRuleException(
            $"'{safeFileName}' could not be verified on this platform.");
    }

    private static void VerifyOpenedHandle(
        SafeFileHandle handle,
        int? unixFd,
        string canonicalDirectory,
        string safeFileName,
        UnixFileInfo? preOpenUnixStat)
    {
        if (OperatingSystem.IsWindows())
        {
            if (GetFileType(handle) != FileTypeDisk)
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' is not a regular disk file and cannot be loaded.");
            }

            if (!GetFileInformationByHandle(handle, out ByHandleFileInformation fileInfo))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be verified as a regular file.");
            }

            if ((fileInfo.FileAttributes & (FileAttributeDirectory | FileAttributeDevice | FileAttributeReparsePoint)) != 0)
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' is not a regular file and cannot be loaded.");
            }

            if (!TryGetWindowsFinalPath(handle, out string finalPath))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be verified inside the profiles directory.");
            }

            string? finalParent = Path.GetDirectoryName(finalPath);
            if (string.IsNullOrEmpty(finalParent) ||
                !string.Equals(
                    TrimTrailingSeparators(finalParent),
                    TrimTrailingSeparators(canonicalDirectory),
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' resolves outside the profiles directory and cannot be loaded.");
            }

            return;
        }

        if (OperatingSystem.IsLinux() || OperatingSystem.IsMacOS())
        {
            if (unixFd is not int fd)
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be verified as a regular file.");
            }

            if (!TryGetUnixFstat(handle, fd, out UnixFileInfo openedStat))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be verified as a regular file.");
            }

            uint openedType = openedStat.Mode & UnixFileTypeMask;
            if (openedType != UnixRegularFileType)
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' is not a regular file and cannot be loaded.");
            }

            if (preOpenUnixStat is UnixFileInfo expected &&
                (openedStat.Device != expected.Device || openedStat.Inode != expected.Inode))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' changed while being opened and cannot be loaded.");
            }

            if (!TryGetUnixFinalPath(handle, fd, out string finalPath))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' could not be verified inside the profiles directory.");
            }

            if (finalPath.EndsWith(" (deleted)", StringComparison.Ordinal))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' was removed while being opened and cannot be loaded.");
            }

            string? finalParent = Path.GetDirectoryName(finalPath);
            StringComparison comparison = OperatingSystem.IsMacOS()
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (string.IsNullOrEmpty(finalParent) ||
                !string.Equals(
                    TrimTrailingSeparators(finalParent),
                    TrimTrailingSeparators(canonicalDirectory),
                    comparison))
            {
                throw new InventoryRuleException(
                    $"'{safeFileName}' resolves outside the profiles directory and cannot be loaded.");
            }

            return;
        }

        throw new InventoryRuleException(
            $"'{safeFileName}' could not be verified as a regular file on this platform.");
    }

    private static string CanonicalizeDirectory(string fullDirectory)
    {
        string resolved = ResolveComponents(fullDirectory);

        if (OperatingSystem.IsWindows() && TryGetWindowsLongPath(resolved, out string longPath))
        {
            resolved = longPath;
        }

        return TrimTrailingSeparators(resolved);
    }

    private static bool TryGetWindowsLongPath(string path, out string longPath)
    {
        longPath = string.Empty;
        StringBuilder buffer = new(2048);
        uint length = GetLongPathName(path, buffer, (uint)buffer.Capacity);

        if (length == 0 || length >= buffer.Capacity)
        {
            return false;
        }

        longPath = Path.GetFullPath(buffer.ToString());
        return true;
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

            if (Directory.Exists(next))
            {
                FileSystemInfo? target = new DirectoryInfo(next).ResolveLinkTarget(returnFinalTarget: true);
                if (target is not null)
                {
                    next = Path.GetFullPath(target.FullName);
                }
            }

            current = next;
        }

        return current;
    }

    private static string TrimTrailingSeparators(string path)
    {
        string root = Path.GetPathRoot(path) ?? string.Empty;
        if (path.Length <= root.Length)
        {
            return path;
        }

        return path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
    }

    private static bool TryGetWindowsFinalPath(SafeFileHandle handle, out string finalPath)
    {
        finalPath = string.Empty;
        int capacity = 2048;

        while (true)
        {
            StringBuilder buffer = new(capacity);
            uint length = GetFinalPathNameByHandle(handle, buffer, (uint)buffer.Capacity, FileNameNormalized);

            if (length == 0)
            {
                return false;
            }

            if (length < buffer.Capacity)
            {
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

            if (capacity >= MaxWindowsFinalPathCapacity || length >= MaxWindowsFinalPathCapacity)
            {
                return false;
            }

            capacity = Math.Min(MaxWindowsFinalPathCapacity, Math.Max(capacity * 2, (int)length + 1));
        }
    }

    private static bool TryGetUnixOpenFlags(out int flags)
    {
        flags = 0;

        if (OperatingSystem.IsMacOS())
        {
            flags = UnixOpenReadOnly | MacOpenNonBlock | MacOpenNoFollow | MacOpenCloExec;
            return true;
        }

        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        int noFollow = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 or Architecture.RiscV64 => LinuxOpenNoFollowX64,
            Architecture.Arm64 => LinuxOpenNoFollowArm64,
            _ => 0,
        };

        if (noFollow == 0)
        {
            return false;
        }

        flags = UnixOpenReadOnly | LinuxOpenNonBlock | noFollow | LinuxOpenCloExec;
        return true;
    }

    private static bool TryGetUnixFinalPath(SafeFileHandle handle, int fd, out string finalPath)
    {
        finalPath = string.Empty;
        bool addedRef = false;

        try
        {
            // Keep the SafeFileHandle refcount > 0 so fd cannot be closed concurrently.
            handle.DangerousAddRef(ref addedRef);

            if (OperatingSystem.IsLinux())
            {
                byte[] buffer = new byte[4096];
                nint count = UnixReadlink($"/proc/self/fd/{fd}", buffer, (nuint)buffer.Length);
                if (count <= 0 || count >= buffer.Length)
                {
                    return false;
                }

                finalPath = Encoding.UTF8.GetString(buffer, 0, (int)count);
                return Path.IsPathRooted(finalPath);
            }

            if (OperatingSystem.IsMacOS())
            {
                byte[] buffer = new byte[4096];
                int result = RuntimeInformation.ProcessArchitecture == Architecture.Arm64
                    ? FcntlMacArm64(fd, MacFcntlGetPath, 0, 0, 0, 0, 0, 0, buffer)
                    : FcntlMacX64(fd, MacFcntlGetPath, buffer);

                if (result != 0)
                {
                    return false;
                }

                int terminator = Array.IndexOf(buffer, (byte)0);
                if (terminator <= 0)
                {
                    return false;
                }

                finalPath = Encoding.UTF8.GetString(buffer, 0, terminator);
                return Path.IsPathRooted(finalPath);
            }

            return false;
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
        finally
        {
            if (addedRef)
            {
                handle.DangerousRelease();
            }
        }
    }

    private static bool TryGetUnixLstat(string path, out UnixFileInfo info)
    {
        info = default;
        if (!TryGetUnixStatOffsets(out UnixStatOffsets offsets))
        {
            return false;
        }

        try
        {
            byte[] buffer = new byte[512];
            int result = UseMacInode64
                ? LstatMacInode64(path, buffer)
                : Lstat(path, buffer);

            if (result != 0)
            {
                return false;
            }

            info = ReadUnixFileInfo(buffer, offsets);
            return true;
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    private static bool TryGetUnixFstat(SafeFileHandle handle, int fd, out UnixFileInfo info)
    {
        info = default;
        if (!TryGetUnixStatOffsets(out UnixStatOffsets offsets))
        {
            return false;
        }

        bool addedRef = false;
        try
        {
            // Keep the SafeFileHandle refcount > 0 so fd cannot be closed concurrently.
            handle.DangerousAddRef(ref addedRef);
            byte[] buffer = new byte[512];
            int result = UseMacInode64
                ? FstatMacInode64(fd, buffer)
                : Fstat(fd, buffer);

            if (result != 0)
            {
                return false;
            }

            info = ReadUnixFileInfo(buffer, offsets);
            return true;
        }
        catch (Exception exception) when (exception is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
        finally
        {
            if (addedRef)
            {
                handle.DangerousRelease();
            }
        }
    }

    private static bool TryGetUnixStatOffsets(out UnixStatOffsets offsets)
    {
        offsets = default;
        if (!Environment.Is64BitProcess)
        {
            return false;
        }

        if (OperatingSystem.IsMacOS())
        {
            offsets = new UnixStatOffsets(DeviceOffset: 0, InodeOffset: 8, ModeOffset: 4, ModeIsUInt16: true);
            return true;
        }

        if (!OperatingSystem.IsLinux())
        {
            return false;
        }

        offsets = RuntimeInformation.ProcessArchitecture switch
        {
            Architecture.X64 => new UnixStatOffsets(0, 8, 24, ModeIsUInt16: false),
            Architecture.Arm64 or Architecture.RiscV64 =>
                new UnixStatOffsets(0, 8, 16, ModeIsUInt16: false),
            _ => default,
        };

        return offsets != default;
    }

    private static UnixFileInfo ReadUnixFileInfo(byte[] buffer, UnixStatOffsets offsets)
    {
        ulong device = offsets.ModeIsUInt16
            ? BitConverter.ToUInt32(buffer, offsets.DeviceOffset)
            : BitConverter.ToUInt64(buffer, offsets.DeviceOffset);
        ulong inode = BitConverter.ToUInt64(buffer, offsets.InodeOffset);
        uint mode = offsets.ModeIsUInt16
            ? BitConverter.ToUInt16(buffer, offsets.ModeOffset)
            : BitConverter.ToUInt32(buffer, offsets.ModeOffset);

        return new UnixFileInfo(device, inode, mode);
    }

    private readonly record struct UnixStatOffsets(
        int DeviceOffset,
        int InodeOffset,
        int ModeOffset,
        bool ModeIsUInt16);

    private readonly record struct UnixFileInfo(ulong Device, ulong Inode, uint Mode);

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
    private static partial uint GetFileType(SafeFileHandle handle);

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

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetLongPathName(
        string shortPath,
        [Out] StringBuilder longPath,
        uint bufferLength);

    [LibraryImport("libc", EntryPoint = "open", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int UnixOpen(string path, int flags);

    [LibraryImport("libc", EntryPoint = "readlink", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint UnixReadlink(string path, [Out] byte[] buffer, nuint bufferSize);

    [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static partial int FcntlMacX64(int fd, int cmd, [Out] byte[] buffer);

    [LibraryImport("libc", EntryPoint = "fcntl", SetLastError = true)]
    private static partial int FcntlMacArm64(
        int fd,
        int cmd,
        nint pad1,
        nint pad2,
        nint pad3,
        nint pad4,
        nint pad5,
        nint pad6,
        [Out] byte[] buffer);

    [LibraryImport("libc", EntryPoint = "lstat", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int Lstat(string path, [Out] byte[] buffer);

    [LibraryImport("libc", EntryPoint = "lstat$INODE64", SetLastError = true, StringMarshalling = StringMarshalling.Utf8)]
    private static partial int LstatMacInode64(string path, [Out] byte[] buffer);

    [LibraryImport("libc", EntryPoint = "fstat", SetLastError = true)]
    private static partial int Fstat(int fd, [Out] byte[] buffer);

    [LibraryImport("libc", EntryPoint = "fstat$INODE64", SetLastError = true)]
    private static partial int FstatMacInode64(int fd, [Out] byte[] buffer);
}
