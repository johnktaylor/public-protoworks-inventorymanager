namespace InventoryManager.Core.Errors;

/// <summary>
/// The selected file is not an Inventory Manager database this build can open.
/// The message is written for users and never contains a path or SQLite internals.
/// </summary>
public sealed class NotAInventoryDatabaseException : Exception
{
    public NotAInventoryDatabaseException()
        : base("The selected file is not an Inventory Manager database. Choose an Inventory Manager database or create a new one.")
    {
    }

    public NotAInventoryDatabaseException(string message)
        : base(message)
    {
    }
}
