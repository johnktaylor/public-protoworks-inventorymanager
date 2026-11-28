namespace InventoryManager.Core.Errors;

/// <summary>
/// The application settings file exists but could not be read or is corrupt.
/// The file is left untouched so the user can inspect or remove it; the message
/// never contains an absolute path.
/// </summary>
public sealed class WorkspaceSettingsException : Exception
{
    public WorkspaceSettingsException()
        : base(
            "The application settings file could not be read. It was not changed. " +
            "Fix or remove the file, then restart the application.")
    {
    }
}
