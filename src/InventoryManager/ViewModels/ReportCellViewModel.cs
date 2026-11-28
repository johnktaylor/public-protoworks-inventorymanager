namespace InventoryManager.ViewModels;

/// <summary>
/// One table cell. The cell has no width or alignment of its own: it reads both
/// from its header column, so dragging a column's separator resizes every
/// realised row cell as well as the header.
/// </summary>
public sealed record ReportCellViewModel(
    string Text,
    ReportColumnViewModel Column);
