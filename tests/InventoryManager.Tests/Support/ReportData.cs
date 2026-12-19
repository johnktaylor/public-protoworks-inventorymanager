using InventoryManager.Core.Reports;

namespace InventoryManager.Tests.Support;

/// <summary>
/// Builds small scripted report snapshots for view-model, exporter, and window
/// tests. Service tests get their reports from the real SQLite query instead.
/// </summary>
public static class ReportData
{
    public static DateTimeOffset GeneratedAt { get; } =
        new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);

    public static InventoryReport Create(
        ReportKind kind = ReportKind.ItemsByContainer,
        IReadOnlyList<ReportRow>? rows = null,
        IReadOnlyList<ReportColumn>? columns = null,
        string scope = "All containers",
        bool isTruncated = false,
        DateTimeOffset? generatedAt = null) =>
        new(
            kind,
            TitleFor(kind),
            scope,
            generatedAt ?? GeneratedAt,
            columns ?? ColumnsFor(kind),
            rows ?? [],
            isTruncated);

    private static ReportRow Row(params string[] cells) => new(cells);

    /// <summary>
    /// A row of the items-by-container shape: name, item id, type, quantity,
    /// container path, container id. The ids default to a stable fake GUID; pass
    /// distinct numbers where the test sorts or asserts on the id cells.
    /// </summary>
    public static ReportRow ItemRow(
        string name,
        string type,
        string quantity,
        string container,
        int itemId = 1,
        int containerId = 1) =>
        Row(name, IdText(itemId), type, quantity, container, IdText(containerId));

    /// <summary>A row of the maintenance report shape: name, item id, type, container, container id, date, status.</summary>
    public static ReportRow MaintenanceRow(
        string name,
        string type,
        string container,
        string maintenanceDate,
        string status,
        int itemId = 1,
        int containerId = 1) =>
        Row(name, IdText(itemId), type, container, IdText(containerId), maintenanceDate, status);

    /// <summary>A row of the expiry report shape: name, item id, type, quantity, container, container id, date, status.</summary>
    public static ReportRow ExpiryRow(
        string name,
        string type,
        string quantity,
        string container,
        string expiryDate,
        string status,
        int itemId = 1,
        int containerId = 1) =>
        Row(name, IdText(itemId), type, quantity, container, IdText(containerId), expiryDate, status);

    /// <summary>
    /// A row of the item-resupply shape: name, item id, type, quantity, minimum,
    /// shortfall, container, container id.
    /// </summary>
    public static ReportRow ResupplyRow(
        string name,
        string type,
        string quantity,
        string minimum,
        string shortfall,
        string container,
        int itemId = 1,
        int containerId = 1) =>
        Row(name, IdText(itemId), type, quantity, minimum, shortfall, container, IdText(containerId));

    /// <summary>
    /// A row of the consumption-log shape: consumed at, item, item id, type,
    /// quantity, container, container id.
    /// </summary>
    public static ReportRow ConsumptionRow(
        string consumedAt,
        string item,
        string type,
        string quantity,
        string container,
        int itemId = 1,
        int containerId = 1) =>
        Row(consumedAt, item, IdText(itemId), type, quantity, container, IdText(containerId));

    /// <summary>A lower-case GUID whose text order follows <paramref name="value"/>.</summary>
    public static string IdText(int value) =>
        Guid.Parse($"00000000-0000-4000-8000-{value:D12}").ToString("D");

    public static ReportRow OverdueItemRow(
        string name,
        string type,
        string quantity,
        string container,
        int itemId = 1,
        int containerId = 1) =>
        new(
            ItemRow(name, type, quantity, container, itemId, containerId).Cells,
            ReportRowEmphasis.Overdue);

    public static ReportRow OverdueMaintenanceRow(
        string name,
        string type,
        string container,
        string maintenanceDate,
        string status,
        int itemId = 1,
        int containerId = 1) =>
        new(
            MaintenanceRow(name, type, container, maintenanceDate, status, itemId, containerId).Cells,
            ReportRowEmphasis.Overdue);

    public static string TitleFor(ReportKind kind) => kind switch
    {
        ReportKind.ItemsByContainer => "Items by container",
        ReportKind.MaintenanceDue => "Upcoming maintenance",
        ReportKind.ExpiringSoon => "Upcoming expiry",
        ReportKind.ItemResupply => "Item resupply",
        ReportKind.ConsumptionLog => "Consumption log",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown report kind."),
    };

    public static IReadOnlyList<ReportColumn> ColumnsFor(ReportKind kind) => kind switch
    {
        ReportKind.ItemsByContainer =>
        [
            new ReportColumn("Item", 3.0),
            new ReportColumn("Item ID", 2.6),
            new ReportColumn("Type", 1.6),
            new ReportColumn("Quantity", 1.0, IsNumeric: true),
            new ReportColumn("Container", 3.0),
            new ReportColumn("Container ID", 2.6),
        ],
        ReportKind.MaintenanceDue =>
        [
            new ReportColumn("Item", 2.2),
            new ReportColumn("Item ID", 2.4),
            new ReportColumn("Type", 1.4),
            new ReportColumn("Container", 2.2),
            new ReportColumn("Container ID", 2.4),
            new ReportColumn("Maintenance date", 1.1),
            new ReportColumn("Status", 1.4, SortKind: ReportColumnSortKind.Status),
        ],
        ReportKind.ExpiringSoon =>
        [
            new ReportColumn("Item", 2.0),
            new ReportColumn("Item ID", 2.4),
            new ReportColumn("Type", 1.3),
            new ReportColumn("Quantity", 0.9, IsNumeric: true),
            new ReportColumn("Container", 2.2),
            new ReportColumn("Container ID", 2.4),
            new ReportColumn("Expiry date", 1.1),
            new ReportColumn("Status", 1.4, SortKind: ReportColumnSortKind.Status),
        ],
        ReportKind.ItemResupply =>
        [
            new ReportColumn("Item", 2.2),
            new ReportColumn("Item ID", 2.4),
            new ReportColumn("Type", 1.4),
            new ReportColumn("Quantity", 0.9, IsNumeric: true),
            new ReportColumn("Minimum", 0.9, IsNumeric: true),
            new ReportColumn("Shortfall", 0.9, IsNumeric: true),
            new ReportColumn("Container", 2.2),
            new ReportColumn("Container ID", 2.4),
        ],
        ReportKind.ConsumptionLog =>
        [
            new ReportColumn("Consumed at", 5.5, SortKind: ReportColumnSortKind.DateTimeOffset),
            new ReportColumn("Item", 2.4),
            new ReportColumn("Item ID", 2.4),
            new ReportColumn("Type", 1.4),
            new ReportColumn("Quantity", 0.9, IsNumeric: true),
            new ReportColumn("Container", 2.2),
            new ReportColumn("Container ID", 2.4),
        ],
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown report kind."),
    };
}
