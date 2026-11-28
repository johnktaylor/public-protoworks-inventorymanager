namespace InventoryManager.Core.Errors;

/// <summary>
/// A file operation failed for a reason this application can describe safely to
/// the user. The message must not contain an absolute path or raw OS internals.
/// </summary>
public sealed class InventoryFileException : IOException
{
    public InventoryFileException(string message)
        : base(message)
    {
    }
}
