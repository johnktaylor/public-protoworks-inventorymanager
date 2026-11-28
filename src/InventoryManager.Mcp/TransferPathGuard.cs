using InventoryManager.Data.Infrastructure;

namespace InventoryManager.Mcp;

/// <summary>
/// Path checks shared by the transfer tools. The application's own services
/// still validate file identity (including hard links) and keep the import source
/// read-only; these checks reject a request before any file is opened.
/// </summary>
internal static class TransferPathGuard
{
    private static readonly string[] DatabaseExtensions = [".db", ".sqlite", ".sqlite3"];

    public static string RequireExportDestination(
        string destinationPath,
        bool overwrite)
    {
        string fullPath = GetFullPath(destinationPath, "destinationPath");

        if (!HasExtension(fullPath, ".jsonl"))
        {
            throw Invalid("Export writes a JSON Lines file. Choose a path ending in .jsonl.");
        }

        // Settings, the active and recent databases, their sidecars, backups,
        // and an existing database file are refused by the data-layer export
        // guard. Keeping that check in one place means this tool cannot drift
        // from the desktop workflow; only the extension, plain-path, and
        // overwrite rules that are specific to the tool live here.
        if (File.Exists(fullPath) && !overwrite)
        {
            throw Invalid(
                "A file already exists at the export destination. Pass overwrite=true to replace it.");
        }

        return fullPath;
    }

    public static string RequireJsonLinesSource(string sourcePath) =>
        RequireRegularFile(sourcePath, ".jsonl");

    public static string RequireDatabaseSource(string sourcePath) =>
        RequireRegularFile(sourcePath, DatabaseExtensions);

    private static string RequireRegularFile(string sourcePath, params string[] extensions)
    {
        string fullPath = GetFullPath(sourcePath, "sourcePath");

        if (!HasExtension(fullPath, extensions))
        {
            string expected = string.Join(", ", extensions);
            throw Invalid($"The source path must end in one of: {expected}.");
        }

        if (!PathIdentity.IsRegularFile(fullPath))
        {
            throw Invalid("The source must be an existing regular file, not a directory or device path.");
        }

        return fullPath;
    }

    private static string GetFullPath(string path, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            throw Invalid($"{parameterName} is required.");
        }

        string fullPath;

        try
        {
            fullPath = Path.GetFullPath(path);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw Invalid($"{parameterName} is not a valid file path.");
        }

        RequirePlainFilePath(fullPath, parameterName);
        return fullPath;
    }

    /// <summary>
    /// On Windows, "C:\folder\file.db:stream" names an alternate data stream of a
    /// file, not the file itself. A stream has no extension of its own, cannot be
    /// opened as a database, and would let a rename or delete of the stream stand
    /// in for a rename or delete of the file, so it is refused outright.
    /// </summary>
    private static void RequirePlainFilePath(string fullPath, string parameterName)
    {
        if (!OperatingSystem.IsWindows())
        {
            // A colon is an ordinary filename character elsewhere.
            return;
        }

        string root = Path.GetPathRoot(fullPath) ?? string.Empty;
        string remainder = fullPath.Length > root.Length ? fullPath[root.Length..] : string.Empty;

        if (remainder.Contains(':'))
        {
            throw Invalid(
                $"{parameterName} must name a plain file, not an alternate data stream or a drive-relative path.");
        }
    }

    private static bool HasExtension(string path, params string[] extensions) =>
        extensions.Any(extension =>
            string.Equals(Path.GetExtension(path), extension, StringComparison.OrdinalIgnoreCase));

    private static ToolFailureException Invalid(string message) =>
        new(ToolErrorCodes.InvalidRequest, message);
}
