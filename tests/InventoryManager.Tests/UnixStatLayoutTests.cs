using System.Runtime.InteropServices;
using InventoryManager.Data.Infrastructure;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The <c>struct stat</c> offset table. The layout is architecture-specific, and
/// reading <c>st_uid</c> or <c>st_mode</c> at the wrong offset silently returns a
/// different field, so every supported mapping is asserted on every host.
/// </summary>
public sealed class UnixStatLayoutTests
{
    [Fact]
    public void X64_UsesTheGlibcX86_64Offsets()
    {
        Assert.True(UnixStatLayout.Select(
            isMacOS: false,
            Architecture.X64,
            is64BitProcess: true,
            out UnixStatOffsets offsets));

        Assert.Equal(0, offsets.DeviceOffset);
        Assert.Equal(8, offsets.InodeOffset);
        Assert.Equal(24, offsets.ModeOffset);
        Assert.Equal(28, offsets.UserIdOffset);
        Assert.False(offsets.ModeIsUInt16);
    }

    [Theory]
    [InlineData(Architecture.Arm64)]
    [InlineData(Architecture.RiscV64)]
    public void Generic64Bit_UsesTheAarch64Offsets(Architecture architecture)
    {
        Assert.True(UnixStatLayout.Select(
            isMacOS: false,
            architecture,
            is64BitProcess: true,
            out UnixStatOffsets offsets));

        Assert.Equal(16, offsets.ModeOffset);
        Assert.Equal(24, offsets.UserIdOffset);
        Assert.False(offsets.ModeIsUInt16);
    }

    [Fact]
    public void MacOS_UsesItsStat64Layout()
    {
        Assert.True(UnixStatLayout.Select(
            isMacOS: true,
            Architecture.Arm64,
            is64BitProcess: true,
            out UnixStatOffsets offsets));

        Assert.Equal(4, offsets.ModeOffset);
        Assert.Equal(16, offsets.UserIdOffset);
        Assert.True(offsets.ModeIsUInt16);
    }

    [Fact]
    public void UnknownOr32BitLayouts_FailClosed()
    {
        Assert.False(UnixStatLayout.Select(false, Architecture.Wasm, true, out _));
        Assert.False(UnixStatLayout.Select(false, Architecture.X86, true, out _));
        Assert.False(UnixStatLayout.Select(false, Architecture.X64, false, out _));
        Assert.False(UnixStatLayout.Select(true, Architecture.Arm64, false, out _));
    }
}
