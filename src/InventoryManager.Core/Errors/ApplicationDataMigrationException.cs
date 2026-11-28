namespace InventoryManager.Core.Errors;

/// <summary>
/// A non-fatal failure while copying legacy application data. The message never
/// contains filesystem paths; startup should continue with the new root.
/// </summary>
public sealed class ApplicationDataMigrationException : Exception
{
    public ApplicationDataMigrationException()
        : base(
            "Existing application data could not be migrated. " +
            "The application will continue with a fresh inventory database.")
    {
    }

    public ApplicationDataMigrationException(Exception innerException)
        : base(
            "Existing application data could not be migrated. " +
            "The application will continue with a fresh inventory database.",
            innerException)
    {
    }
}
