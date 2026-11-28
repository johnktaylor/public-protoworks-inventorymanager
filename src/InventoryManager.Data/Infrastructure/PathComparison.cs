namespace InventoryManager.Data.Infrastructure;

/// <summary>
/// Windows paths are case-insensitive. Linux and macOS are treated as
/// case-sensitive here; same-file checks on macOS use real identity for existing
/// files before falling back to this ordinal comparison, because a macOS volume
/// may be case-sensitive.
/// </summary>
internal static class PathComparison
{
    public static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows()
            ? StringComparer.OrdinalIgnoreCase
            : StringComparer.Ordinal;

    public static StringComparison Comparison { get; } =
        OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;
}
