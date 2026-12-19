using System.Runtime.InteropServices;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Creates a Windows hard link, so a test can prove that an alias with a
/// different path is recognised as the same file. .NET has no managed API for
/// this, and the link target is never written to.
/// </summary>
internal static partial class HardLink
{
    /// <summary>Creates <paramref name="linkPath"/> as another name for <paramref name="targetPath"/>.</summary>
    /// <returns>False when the platform or file system cannot create hard links.</returns>
    public static bool TryCreate(string linkPath, string targetPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        try
        {
            return CreateHardLinkW(linkPath, targetPath, IntPtr.Zero);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLinkW(
        string newFileName,
        string existingFileName,
        IntPtr securityAttributes);
}
