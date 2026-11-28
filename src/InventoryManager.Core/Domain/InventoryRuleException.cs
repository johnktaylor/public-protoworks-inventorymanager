namespace InventoryManager.Core.Domain;

/// <summary>
/// Thrown when an operation would break an inventory invariant or a validation
/// rule. Callers can surface the message directly; it is written for users.
/// </summary>
public sealed class InventoryRuleException : Exception
{
    public InventoryRuleException(string message)
        : base(message)
    {
    }

    public InventoryRuleException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>
    /// True when the write was rejected because the caller's copy of the node is
    /// stale. An API maps this to 409 Conflict; every other rule failure is a
    /// 400. The message is still user-facing and unchanged.
    /// </summary>
    public bool IsConflict { get; init; }
}
