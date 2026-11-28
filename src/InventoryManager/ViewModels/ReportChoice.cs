using InventoryManager.Core.Reports;

namespace InventoryManager.ViewModels;

/// <summary>One entry in the report selector.</summary>
public sealed record ReportChoice(ReportKind Kind, string DisplayName);
