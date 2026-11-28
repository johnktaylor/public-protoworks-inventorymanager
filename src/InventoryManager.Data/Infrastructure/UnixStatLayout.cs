using System.Runtime.InteropServices;

namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Byte offsets into the platform's <c>struct stat</c> buffer. The layout is not
/// the same on every 64-bit Unix: x86-64 Linux puts <c>st_nlink</c> and
/// <c>st_mode</c> before <c>st_uid</c>, while aarch64/riscv64 (and the generic
/// 64-bit layout) put <c>st_mode</c> directly after <c>st_ino</c>. macOS has its
/// own <c>stat64</c> layout.
/// </summary>
internal readonly record struct UnixStatOffsets(
    int DeviceOffset,
    int InodeOffset,
    int ModeOffset,
    int UserIdOffset,
    bool ModeIsUInt16);

/// <summary>
/// Resolves the <c>struct stat</c> layout for the current process and reads its
/// fields. Both <see cref="PathIdentity"/> and <see cref="ImportStaging"/> use
/// this so identity, file type, and ownership never disagree about offsets.
/// Unknown architectures fail closed and callers fall back to portable checks.
/// </summary>
internal static class UnixStatLayout
{
    /// <summary>
    /// True when this process has a known 64-bit Unix layout. A 32-bit process
    /// uses narrower, layout-dependent fields that this build does not model, so
    /// callers fall back instead of reading at the wrong offset.
    /// </summary>
    public static bool TryGet(out UnixStatOffsets offsets)
    {
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
        {
            offsets = default;
            return false;
        }

        return Select(
            OperatingSystem.IsMacOS(),
            RuntimeInformation.ProcessArchitecture,
            Environment.Is64BitProcess,
            out offsets);
    }

    /// <summary>
    /// The pure layout decision, split out so every architecture mapping can be
    /// tested on any host.
    /// </summary>
    internal static bool Select(
        bool isMacOS,
        Architecture architecture,
        bool is64BitProcess,
        out UnixStatOffsets offsets)
    {
        offsets = default;

        if (!is64BitProcess)
        {
            return false;
        }

        if (isMacOS)
        {
            offsets = new UnixStatOffsets(
                DeviceOffset: 0,
                InodeOffset: 8,
                ModeOffset: 4,
                UserIdOffset: 16,
                ModeIsUInt16: true);
            return true;
        }

        offsets = architecture switch
        {
            Architecture.X64 => new UnixStatOffsets(0, 8, 24, 28, ModeIsUInt16: false),
            Architecture.Arm64 or Architecture.RiscV64 =>
                new UnixStatOffsets(0, 8, 16, 24, ModeIsUInt16: false),
            _ => default,
        };

        return offsets != default;
    }

    public static ulong ReadDevice(byte[] buffer, UnixStatOffsets offsets) =>
        offsets.ModeIsUInt16
            ? BitConverter.ToUInt32(buffer, offsets.DeviceOffset)
            : BitConverter.ToUInt64(buffer, offsets.DeviceOffset);

    public static ulong ReadInode(byte[] buffer, UnixStatOffsets offsets) =>
        BitConverter.ToUInt64(buffer, offsets.InodeOffset);

    public static uint ReadMode(byte[] buffer, UnixStatOffsets offsets) =>
        offsets.ModeIsUInt16
            ? BitConverter.ToUInt16(buffer, offsets.ModeOffset)
            : BitConverter.ToUInt32(buffer, offsets.ModeOffset);

    public static uint ReadUserId(byte[] buffer, UnixStatOffsets offsets) =>
        BitConverter.ToUInt32(buffer, offsets.UserIdOffset);
}
