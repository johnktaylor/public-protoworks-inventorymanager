namespace InventoryManager.Data.Transfer;

/// <summary>
/// Transfer configuration supplied by the composition root: the application
/// version written into manifests and the import resource budgets.
/// </summary>
public sealed record ImportExportOptions(string AppVersion, ImportLimits Limits)
{
    public static ImportExportOptions Default { get; } = new("0.0.0", ImportLimits.Default);
}
