namespace InventoryManager.Core.Reports;

/// <summary>Rendering emphasis a report row asks for.</summary>
public enum ReportRowEmphasis
{
    None,

    /// <summary>The row's date is before today.</summary>
    Overdue,
}
