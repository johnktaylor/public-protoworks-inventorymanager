using System.Globalization;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Reports;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Builds read-only report snapshots over one branch of the inventory tree.
/// </summary>
/// <remarks>
/// Each call opens one short-lived context and projects only the columns the
/// report needs; it never writes and holds no state between calls. Container
/// paths and descendant sets are built iteratively from a single container
/// projection, so a deep tree cannot exhaust the call stack. Content items are
/// excluded by their <see cref="ItemKind"/>, never by quantity or a missing date.
/// </remarks>
public sealed class InventoryReportService : IInventoryReportService
{
    /// <summary>Matches the ancestor cap used by the tree query service.</summary>
    private const int MaxPathDepth = 1000;

    /// <summary>
    /// Upper bound on the total characters spent on container paths in one
    /// snapshot. A crafted or imported database can hold an enormous number of
    /// deeply nested containers; this keeps the snapshot's memory bounded.
    /// </summary>
    private const int MaxTotalPathCharacters = 4_000_000;

    private const string PathEllipsis = "…";

    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;

    public InventoryReportService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider;
    }

    public async Task<InventoryReport> BuildAsync(
        ReportKind kind,
        Guid? containerId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory
            .CreateDbContextAsync(cancellationToken)
            .ConfigureAwait(false);

        await context.Database.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);

        // One read transaction gives containers and items the same snapshot even
        // if another connection (for example the MCP server) writes while the
        // report is being built. Without it, an item could reference a container
        // that the second query no longer sees. The transaction must be deferred:
        // the default BEGIN IMMEDIATE takes SQLite's single writer slot, which
        // would block concurrent writes (or fail the report) and break the
        // read-only contract.
        SqliteConnection connection = (SqliteConnection)context.Database.GetDbConnection();
        await using SqliteTransaction transaction = connection.BeginTransaction(deferred: true);
        await context.Database
            .UseTransactionAsync(transaction, cancellationToken)
            .ConfigureAwait(false);

        // The consumption log is not part of the container tree, so it needs none
        // of the container, item, or path queries below. Its rows carry their own
        // snapshot of every name, and the report never takes a container scope.
        if (kind == ReportKind.ConsumptionLog)
        {
            InventoryReport consumptionReport = await BuildConsumptionLogAsync(
                context,
                cancellationToken).ConfigureAwait(false);

            await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
            return consumptionReport;
        }

        var containerRows = await context.Containers
            .AsNoTracking()
            .Select(container => new
            {
                container.Id,
                container.ParentContainerId,
                container.Name,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        Dictionary<Guid, ContainerRow> containersById = containerRows.ToDictionary(
            row => row.Id,
            row => new ContainerRow(row.Id, row.ParentContainerId, row.Name));

        if (containerId is Guid selectedId && !containersById.ContainsKey(selectedId))
        {
            return BuildEmpty(kind, "The selected container no longer exists.");
        }

        HashSet<Guid>? subtreeIds = containerId is Guid rootId
            ? CollectSubtreeIds(rootId, containersById)
            : null;

        IQueryable<Item> itemQuery = context.Items
            .AsNoTracking()
            .Where(item =>
                item.ItemType!.Kind == ItemKind.Food ||
                item.ItemType!.Kind == ItemKind.Equipment);

        // A resupply report only wants ordinary items whose desired minimum is set
        // and whose quantity is strictly below it.
        if (kind == ReportKind.ItemResupply)
        {
            itemQuery = itemQuery.Where(item =>
                item.MinimumQuantity > 0 &&
                item.Quantity < item.MinimumQuantity);
        }

        // The maintenance and expiry reports only look at dated items, so filter
        // in SQL rather than materialising undated rows just to discard them.
        if (kind == ReportKind.MaintenanceDue)
        {
            itemQuery = itemQuery.Where(item => item.MaintenanceDate != null);
        }
        else if (kind == ReportKind.ExpiringSoon)
        {
            itemQuery = itemQuery.Where(item => item.ExpiryDate != null);
        }

        var itemRows = await itemQuery
            .Select(item => new
            {
                item.Id,
                item.Name,
                TypeName = item.ItemType!.Name,
                item.Quantity,
                item.MinimumQuantity,
                item.ExpiryDate,
                item.MaintenanceDate,
                item.ContainerId,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);

        List<ItemRow> scopedItems = itemRows
            .Where(item => subtreeIds is null || subtreeIds.Contains(item.ContainerId))
            .Select(item => new ItemRow(
                item.Id,
                item.Name,
                item.TypeName,
                item.Quantity,
                item.MinimumQuantity,
                item.ExpiryDate,
                item.MaintenanceDate,
                item.ContainerId))
            .ToList();

        // Only build paths that the snapshot actually shows: the scope container
        // and the containers holding the scoped items. Building a path for every
        // container in the database is wasted work on a large inventory.
        HashSet<Guid> pathContainerIds = scopedItems
            .Select(item => item.ContainerId)
            .ToHashSet();

        if (containerId is Guid scopeId && scopeId != ReservedContainers.RootId)
        {
            pathContainerIds.Add(scopeId);
        }

        Dictionary<Guid, string> containerPaths = BuildContainerPaths(
            pathContainerIds,
            containersById);

        List<ReportItem> items = scopedItems
            .Select(item => new ReportItem(
                item.Id,
                item.Name,
                item.TypeName,
                item.Quantity,
                item.MinimumQuantity,
                item.ExpiryDate,
                item.MaintenanceDate,
                item.ContainerId,
                containerPaths.TryGetValue(item.ContainerId, out string? path)
                    ? path
                    : "Unknown container"))
            .ToList();

        DateOnly today = DateOnly.FromDateTime(_timeProvider.GetLocalNow().DateTime);
        List<ReportRow> rows = kind switch
        {
            ReportKind.ItemsByContainer => BuildItemsByContainerRows(items),
            ReportKind.MaintenanceDue => BuildMaintenanceRows(items, today),
            ReportKind.ExpiringSoon => BuildExpiryRows(items, today),
            ReportKind.ItemResupply => BuildResupplyRows(items),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown report kind."),
        };

        bool isTruncated = rows.Count > InventoryReportLimits.MaxRows;

        if (isTruncated)
        {
            rows = rows.Take(InventoryReportLimits.MaxRows).ToList();
        }

        string scope = DescribeScope(containerId, containerPaths);

        if (isTruncated)
        {
            scope += $" (showing the first {InventoryReportLimits.MaxRows.ToString("N0", CultureInfo.InvariantCulture)} rows)";
        }

        return new InventoryReport(
            kind,
            TitleFor(kind),
            scope,
            _timeProvider.GetUtcNow(),
            ColumnsFor(kind),
            rows,
            isTruncated);
    }

    private async Task<InventoryReport> BuildConsumptionLogAsync(
        InventoryDbContext context,
        CancellationToken cancellationToken)
    {
        // Order by the database-generated id rather than ConsumedAt: EF Core's
        // SQLite provider cannot translate ordering by DateTimeOffset. The log is
        // append-only and its id is monotonic, so the newest row is the newest
        // consumption, and the id also breaks ties between equal timestamps.
        // SQLite does not enforce the migration's maxLength, so a crafted or
        // imported database can hold oversized names. Bound each column in SQL
        // (the same substr projection the movement-log reader uses) before the
        // rows are materialised, then sanitise the bounded text in memory so a
        // control character cannot reach the report.
        var entries = await context.ConsumptionLogEntries
            .AsNoTracking()
            .OrderByDescending(entry => entry.Id)
            .Take(InventoryReportLimits.MaxRows + 1)
            .Select(entry => new
            {
                entry.ConsumedAt,
                ItemName = entry.ItemName.Substring(0, NameRules.MaxNodeNameLength),
                entry.ItemId,
                TypeName = entry.TypeName.Substring(0, NameRules.MaxTypeNameLength),
                entry.Quantity,
                ContainerName = entry.ContainerName.Substring(0, NameRules.MaxNodeNameLength),
                entry.ContainerId,
            })
            .ToListAsync(cancellationToken)
            .ConfigureAwait(false);

        bool isTruncated = entries.Count > InventoryReportLimits.MaxRows;

        if (isTruncated)
        {
            entries = entries.Take(InventoryReportLimits.MaxRows).ToList();
        }

        List<ReportRow> rows = entries
            .Select(entry => new ReportRow(
            [
                FormatConsumedAt(entry.ConsumedAt),
                NameRules.ToDisplaySafeText(entry.ItemName),
                FormatId(entry.ItemId),
                NameRules.ToDisplaySafeText(entry.TypeName),
                FormatQuantity(entry.Quantity),
                NameRules.ToDisplaySafeText(entry.ContainerName),
                FormatId(entry.ContainerId),
            ]))
            .ToList();

        string scope = "All consumption history";

        if (isTruncated)
        {
            scope += $" (showing the first {InventoryReportLimits.MaxRows.ToString("N0", CultureInfo.InvariantCulture)} rows)";
        }

        return new InventoryReport(
            ReportKind.ConsumptionLog,
            TitleFor(ReportKind.ConsumptionLog),
            scope,
            _timeProvider.GetUtcNow(),
            ColumnsFor(ReportKind.ConsumptionLog),
            rows,
            isTruncated);
    }

    private static List<ReportRow> BuildItemsByContainerRows(IEnumerable<ReportItem> items) =>
        items
            .OrderBy(item => item.ContainerPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => new ReportRow(
            [
                item.Name,
                FormatId(item.Id),
                item.TypeName,
                FormatQuantity(item.Quantity),
                item.ContainerPath,
                FormatId(item.ContainerId),
            ]))
            .ToList();

    private static List<ReportRow> BuildMaintenanceRows(IEnumerable<ReportItem> items, DateOnly today) =>
        items
            .Where(item => item.MaintenanceDate is not null)
            .OrderBy(item => item.MaintenanceDate)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item =>
            {
                DateOnly date = item.MaintenanceDate!.Value;
                return new ReportRow(
                [
                    item.Name,
                    FormatId(item.Id),
                    item.TypeName,
                    item.ContainerPath,
                    FormatId(item.ContainerId),
                    FormatDate(date),
                    MaintenanceStatus(date, today),
                ],
                date < today ? ReportRowEmphasis.Overdue : ReportRowEmphasis.None);
            })
            .ToList();

    private static List<ReportRow> BuildExpiryRows(IEnumerable<ReportItem> items, DateOnly today) =>
        items
            .Where(item => item.ExpiryDate is not null)
            .OrderBy(item => item.ExpiryDate)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item =>
            {
                DateOnly date = item.ExpiryDate!.Value;
                return new ReportRow(
                [
                    item.Name,
                    FormatId(item.Id),
                    item.TypeName,
                    FormatQuantity(item.Quantity),
                    item.ContainerPath,
                    FormatId(item.ContainerId),
                    FormatDate(date),
                    ExpiryStatus(date, today),
                ],
                date < today ? ReportRowEmphasis.Overdue : ReportRowEmphasis.None);
            })
            .ToList();

    private static List<ReportRow> BuildResupplyRows(IEnumerable<ReportItem> items) =>
        items
            .OrderBy(item => item.ContainerPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase)
            .Select(item => new ReportRow(
            [
                item.Name,
                FormatId(item.Id),
                item.TypeName,
                FormatQuantity(item.Quantity),
                FormatQuantity(item.MinimumQuantity),
                FormatQuantity(item.MinimumQuantity - item.Quantity),
                item.ContainerPath,
                FormatId(item.ContainerId),
            ]))
            .ToList();

    private InventoryReport BuildEmpty(ReportKind kind, string scope) =>
        new(
            kind,
            TitleFor(kind),
            scope,
            _timeProvider.GetUtcNow(),
            ColumnsFor(kind),
            [],
            IsTruncated: false);

    private static string DescribeScope(
        Guid? containerId,
        Dictionary<Guid, string> containerPaths)
    {
        if (containerId is null || containerId == ReservedContainers.RootId)
        {
            return "All containers";
        }

        return containerPaths.TryGetValue(containerId.Value, out string? path)
            ? path
            : "The selected container no longer exists.";
    }

    /// <summary>
    /// Builds a path only for the requested containers, from Root down, omitting
    /// Root itself. The walk is iterative, stops on a repeated id, and stops
    /// after a bounded depth, so a damaged tree cannot loop or allocate forever.
    /// Once the total character budget is exhausted, remaining paths degrade to a
    /// short ellipsis plus the container's own name.
    /// </summary>
    private static Dictionary<Guid, string> BuildContainerPaths(
        IEnumerable<Guid> containerIds,
        IReadOnlyDictionary<Guid, ContainerRow> containersById)
    {
        Dictionary<Guid, string> paths = [];

        int remainingCharacters = MaxTotalPathCharacters;

        foreach (Guid id in containerIds)
        {
            if (paths.ContainsKey(id) ||
                !containersById.TryGetValue(id, out ContainerRow? container))
            {
                continue;
            }

            string path;

            if (remainingCharacters <= 0)
            {
                path = $"{PathEllipsis}/{container.Name}";
            }
            else
            {
                path = BuildContainerPath(container, containersById);
                remainingCharacters -= path.Length;
            }

            paths[id] = path;
        }

        return paths;
    }

    private static string BuildContainerPath(
        ContainerRow container,
        IReadOnlyDictionary<Guid, ContainerRow> containersById)
    {
        List<string> names = [];
        HashSet<Guid> visited = [];

        ContainerRow? current = container;
        bool isTruncated = false;
        int depth = 0;

        while (current is not null && visited.Add(current.Id))
        {
            if (depth >= MaxPathDepth)
            {
                // A tree deeper than the cap is damaged. Show a visibly
                // truncated path instead of walking without bound.
                isTruncated = true;
                break;
            }

            if (current.Id != ReservedContainers.RootId)
            {
                names.Add(current.Name);
            }

            current = current.ParentContainerId is Guid parentId &&
                      containersById.TryGetValue(parentId, out ContainerRow? parent)
                ? parent
                : null;
            depth++;
        }

        names.Reverse();

        if (isTruncated)
        {
            names.Insert(0, PathEllipsis);
        }

        return names.Count == 0 ? container.Name : string.Join(" / ", names);
    }

    /// <summary>Collects a container and all of its descendants without recursion.</summary>
    private static HashSet<Guid> CollectSubtreeIds(
        Guid rootId,
        IReadOnlyDictionary<Guid, ContainerRow> containersById)
    {
        Dictionary<Guid, List<Guid>> childrenByParent = containersById.Values
            .Where(container => container.ParentContainerId is not null)
            .GroupBy(container => container.ParentContainerId!.Value)
            .ToDictionary(
                group => group.Key,
                group => group.Select(container => container.Id).ToList());

        HashSet<Guid> subtree = [];
        Queue<Guid> pending = new();
        pending.Enqueue(rootId);

        while (pending.Count > 0)
        {
            Guid id = pending.Dequeue();

            if (!subtree.Add(id))
            {
                continue;
            }

            if (childrenByParent.TryGetValue(id, out List<Guid>? children))
            {
                foreach (Guid child in children)
                {
                    pending.Enqueue(child);
                }
            }
        }

        return subtree;
    }

    private static string MaintenanceStatus(DateOnly date, DateOnly today)
    {
        int days = date.DayNumber - today.DayNumber;

        if (days < 0)
        {
            int overdueDays = -days;
            return $"Overdue by {overdueDays} {DayWord(overdueDays)}";
        }

        return days == 0
            ? "Due today"
            : $"Due in {days} {DayWord(days)}";
    }

    private static string ExpiryStatus(DateOnly date, DateOnly today)
    {
        int days = date.DayNumber - today.DayNumber;

        if (days < 0)
        {
            int expiredDays = -days;
            return $"Expired {expiredDays} {DayWord(expiredDays)} ago";
        }

        return days == 0
            ? "Expires today"
            : $"Expires in {days} {DayWord(days)}";
    }

    private static string DayWord(int days) => days == 1 ? "day" : "days";

    private static string FormatDate(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string FormatQuantity(double value) =>
        value.ToString("0.#########", CultureInfo.InvariantCulture);

    private static string FormatConsumedAt(DateTimeOffset value) =>
        value.ToLocalTime().ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture);

    private static string FormatId(Guid value) =>
        value.ToString("D", CultureInfo.InvariantCulture);

    private static string TitleFor(ReportKind kind) => kind switch
    {
        ReportKind.ItemsByContainer => "Items by container",
        ReportKind.MaintenanceDue => "Upcoming maintenance",
        ReportKind.ExpiringSoon => "Upcoming expiry",
        ReportKind.ItemResupply => "Item resupply",
        ReportKind.ConsumptionLog => "Consumption log",
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown report kind."),
    };

    private static IReadOnlyList<ReportColumn> ColumnsFor(ReportKind kind) => kind switch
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
            // Wide enough for the 23-character "yyyy-MM-dd HH:mm zzz" value at
            // the window's default table width; a narrower weight ellipsized
            // the offset.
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

    private sealed record ContainerRow(Guid Id, Guid? ParentContainerId, string Name);

    private sealed record ItemRow(
        Guid Id,
        string Name,
        string TypeName,
        double Quantity,
        double MinimumQuantity,
        DateOnly? ExpiryDate,
        DateOnly? MaintenanceDate,
        Guid ContainerId);

    private sealed record ReportItem(
        Guid Id,
        string Name,
        string TypeName,
        double Quantity,
        double MinimumQuantity,
        DateOnly? ExpiryDate,
        DateOnly? MaintenanceDate,
        Guid ContainerId,
        string ContainerPath);
}
