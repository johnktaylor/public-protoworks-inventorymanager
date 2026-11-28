namespace InventoryManager.Core.Errors;

/// <summary>
/// A supplied credential is wrong. The message is deliberately generic so a
/// caller cannot use it to learn whether a user name exists.
/// </summary>
public sealed class AuthenticationFailedException : Exception
{
    public AuthenticationFailedException()
        : base("The supplied credentials are not valid.")
    {
    }

    public AuthenticationFailedException(string message)
        : base(message)
    {
    }
}
