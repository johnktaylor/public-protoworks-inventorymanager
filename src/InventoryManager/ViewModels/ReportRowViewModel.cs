namespace InventoryManager.ViewModels;

/// <summary>One rendered report row.</summary>
public sealed record ReportRowViewModel(
    IReadOnlyList<ReportCellViewModel> Cells,
    bool IsOverdue,
    bool IsAlternate);
