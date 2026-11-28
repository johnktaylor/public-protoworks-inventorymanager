namespace InventoryManager.Server.Http;

/// <summary>
/// A request that is well formed HTTP but not valid for the endpoint. Mapped to
/// 400 with the message as the ProblemDetails detail.
/// </summary>
internal sealed class BadRequestException : Exception
{
    public BadRequestException(string message)
        : base(message)
    {
    }
}
