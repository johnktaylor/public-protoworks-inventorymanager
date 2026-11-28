namespace InventoryManager.Core.Errors;

/// <summary>
/// Thrown when an import source is malformed or cannot be merged safely. The
/// target database is left untouched.
/// </summary>
public sealed class ImportException : Exception
{
    public ImportException(string message)
        : base(message)
    {
    }

    /// <summary>The 1-based line in a JSON Lines source, or null for a SQLite source.</summary>
    public ImportException(string message, int sourceLine)
        : base(sourceLine > 0 ? $"Line {sourceLine}: {message}" : message)
    {
        SourceLine = sourceLine > 0 ? sourceLine : null;
    }

    public int? SourceLine { get; }
}
