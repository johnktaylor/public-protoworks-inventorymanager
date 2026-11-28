using System.Runtime.InteropServices;
using System.Text;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Resolves the Windows 8.3 short name of a file, so a test can prove that the
/// destination guard judges the real file rather than the alias. .NET has no
/// managed API for this.
/// </summary>
internal static class ShortPath
{
    /// <summary>
    /// Returns the short name of <paramref name="path"/>, or false when the
    /// platform is not Windows or the volume does not generate 8.3 names.
    /// </summary>
    public static bool TryGet(string path, out string shortPath)
    {
        shortPath = path;

        if (!OperatingSystem.IsWindows())
        {
            return false;
        }

        StringBuilder buffer = new(260);
        uint length = GetShortPathNameW(path, buffer, (uint)buffer.Capacity);

        if (length == 0 || length >= buffer.Capacity)
        {
            return false;
        }

        shortPath = buffer.ToString();
        return true;
    }

    [DllImport("kernel32.dll", EntryPoint = "GetShortPathNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern uint GetShortPathNameW(
        string longPath,
        [Out] StringBuilder shortPath,
        uint shortPathLength);
}
