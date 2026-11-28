namespace InventoryManager.Core.Reports;

/// <summary>The reports the application can build from the active database.</summary>
public enum ReportKind
{
    /// <summary>Every ordinary item and the container it is stored in.</summary>
    ItemsByContainer,

    /// <summary>Items with a maintenance date, oldest date first.</summary>
    MaintenanceDue,

    /// <summary>Items with an expiry date, oldest date first.</summary>
    ExpiringSoon,

    /// <summary>
    /// Ordinary items whose quantity is below their desired minimum, ordered by
    /// container path and then item name.
    /// </summary>
    ItemResupply,

    /// <summary>Every consumption-log entry, newest first. Covers all history.</summary>
    ConsumptionLog,
}
