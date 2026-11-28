namespace InventoryManager.Mcp;

/// <summary>
/// A tool failure the caller can act on. The executor turns it into an error
/// result instead of the generic message used for unexpected exceptions.
/// </summary>
internal sealed class ToolFailureException : Exception
{
    public ToolFailureException(string code, string message)
        : base(message)
    {
        Code = code;
    }

    public string Code { get; }
}
