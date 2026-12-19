using System.Globalization;
using System.Text;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Core.Reports;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The report query against a real, migrated SQLite file. Every test owns its
/// temporary database; no report is asserted against a mocked database.
/// </summary>
public sealed class InventoryReportServiceTests : DatabaseTest
{
    private static readonly DateOnly Today = new(2026, 10, 29);

    [Fact]
    public async Task ItemsByContainer_FormatsPathsAndOrdersByPathThenItemName()
    {
        Guid kitchen = await Db.AddContainerAsync("Kitchen", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", kitchen);
        Guid pantry = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);

        Guid beans = await Db.AddItemAsync("Beans", shelf, quantity: 2.5);
        Guid apples = await Db.AddItemAsync("Apples", shelf, quantity: 3);
        Guid rice = await Db.AddItemAsync("Rice", kitchen, quantity: 1);
        Guid lamp = await Db.AddItemAsync("Lamp", pantry, TestInventory.LightingTypeId, quantity: 1.25);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            containerId: null);

        Assert.Equal(ReportKind.ItemsByContainer, report.Kind);
        Assert.Equal("Items by container", report.Title);
        Assert.Equal("All containers", report.Scope);
        Assert.Equal(ReportData.GeneratedAt, report.GeneratedAt);
        Assert.False(report.IsTruncated);

        Assert.Equal(
            ["Item", "Item ID", "Type", "Quantity", "Container", "Container ID"],
            report.Columns.Select(column => column.Header));
        Assert.Equal(
            [false, false, false, true, false, false],
            report.Columns.Select(column => column.IsNumeric));

        Assert.Equal(
            [
                $"Rice|{Id(rice)}|Canned Food|1|Storage / Kitchen|{Id(kitchen)}",
                $"Apples|{Id(apples)}|Canned Food|3|Storage / Kitchen / Shelf|{Id(shelf)}",
                $"Beans|{Id(beans)}|Canned Food|2.5|Storage / Kitchen / Shelf|{Id(shelf)}",
                $"Lamp|{Id(lamp)}|Lighting|1.25|Storage / Pantry|{Id(pantry)}",
            ],
            report.Rows.Select(row => string.Join("|", row.Cells)));
    }

    [Theory]
    [InlineData(ReportKind.ItemsByContainer)]
    [InlineData(ReportKind.MaintenanceDue)]
    [InlineData(ReportKind.ExpiringSoon)]
    [InlineData(ReportKind.ItemResupply)]
    [InlineData(ReportKind.ConsumptionLog)]
    public async Task ScriptedReportColumns_MatchTheServiceColumns(ReportKind kind)
    {
        InventoryReport report = await Db.ReportService.BuildAsync(kind, containerId: null);

        // View-model and window tests render ReportData's scripted snapshot, so
        // its columns must not drift from the real query's headers, weights,
        // numeric flags, and sortability. The id columns are part of that
        // contract: every report names both the item and its container.
        Assert.Equal(ReportData.ColumnsFor(kind), report.Columns);

        string[] headers = report.Columns.Select(column => column.Header).ToArray();
        Assert.Contains("Item ID", headers);
        Assert.Contains("Container ID", headers);
    }

    [Fact]
    public async Task ItemsByContainer_ExcludesNoteListAndAttachmentItems()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box);
        await Db.AddItemAsync("A note", box, BuiltInTypes.NoteItemTypeId);
        await Db.AddItemAsync("A list", box, BuiltInTypes.ListItemTypeId);

        using MemoryStream content = new(Encoding.UTF8.GetBytes("manual"));
        await Db.Attachments.AddAsync(box, "manual.txt", "text/plain", content);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            containerId: null);

        Assert.Equal("Beans", Assert.Single(report.Rows).Cells[0]);
    }

    [Fact]
    public async Task ItemsByContainer_ScopedToANestedContainer_IncludesDescendantsButNotSiblings()
    {
        Guid kitchen = await Db.AddContainerAsync("Kitchen", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", kitchen);
        Guid pantry = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);

        await Db.AddItemAsync("Rice", kitchen);
        await Db.AddItemAsync("Beans", shelf);
        await Db.AddItemAsync("Flour", pantry);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            kitchen);

        Assert.Equal("Storage / Kitchen", report.Scope);
        Assert.Equal(["Rice", "Beans"], report.Rows.Select(row => row.Cells[0]));
    }

    [Fact]
    public async Task ItemsByContainer_ScopedToALeafContainer_IncludesOnlyItsDirectItems()
    {
        Guid kitchen = await Db.AddContainerAsync("Kitchen", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", kitchen);

        await Db.AddItemAsync("Rice", kitchen);
        await Db.AddItemAsync("Beans", shelf);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            shelf);

        Assert.Equal("Storage / Kitchen / Shelf", report.Scope);
        Assert.Equal("Beans", Assert.Single(report.Rows).Cells[0]);
    }

    [Fact]
    public async Task ItemsByContainer_WithNullScope_ReportsTheWholeDatabase()
    {
        Guid kitchen = await Db.AddContainerAsync("Kitchen", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await Db.AddItemAsync("Rice", kitchen);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            containerId: null);

        Assert.Equal("All containers", report.Scope);
        Assert.Equal(["Beans", "Rice"], report.Rows.Select(row => row.Cells[0]).Order());
    }

    [Fact]
    public async Task ItemsByContainer_WithRootScope_ReportsTheWholeDatabase()
    {
        Guid kitchen = await Db.AddContainerAsync("Kitchen", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        await Db.AddItemAsync("Rice", kitchen);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            ReservedContainers.RootId);

        Assert.Equal("All containers", report.Scope);
        Assert.Equal(2, report.Rows.Count);
    }

    [Fact]
    public async Task BuildAsync_WithAnUnknownContainer_ReturnsAnEmptyReportThatExplainsWhy()
    {
        await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            Guid.NewGuid());

        Assert.Empty(report.Rows);
        Assert.False(report.IsTruncated);
        Assert.Equal("The selected container no longer exists.", report.Scope);
        Assert.Equal(
            ["Item", "Item ID", "Type", "Quantity", "Container", "Container ID"],
            report.Columns.Select(column => column.Header));
    }

    [Fact]
    public async Task MaintenanceDue_OrdersByDate_AndFormatsEachStatus()
    {
        Guid shed = await Db.AddContainerAsync("Shed", ReservedContainers.MainId);
        Guid overdue = await Db.AddItemAsync("Overdue", shed, TestInventory.LightingTypeId, maintenanceDate: new DateOnly(2026, 10, 27));
        Guid today = await Db.AddItemAsync("Today", shed, TestInventory.LightingTypeId, maintenanceDate: Today);
        Guid tomorrow = await Db.AddItemAsync("Tomorrow", shed, TestInventory.LightingTypeId, maintenanceDate: new DateOnly(2026, 10, 30));
        Guid nextWeek = await Db.AddItemAsync("Next week", shed, TestInventory.LightingTypeId, maintenanceDate: new DateOnly(2026, 11, 5));
        await Db.AddItemAsync("Undated", shed, TestInventory.LightingTypeId);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.MaintenanceDue,
            containerId: null);

        Assert.Equal("Upcoming maintenance", report.Title);
        Assert.Equal(
            ["Item", "Item ID", "Type", "Container", "Container ID", "Maintenance date", "Status"],
            report.Columns.Select(column => column.Header));

        Assert.Equal(
            [
                $"Overdue|{Id(overdue)}|Lighting|Storage / Shed|{Id(shed)}|2026-10-27|Overdue by 2 days",
                $"Today|{Id(today)}|Lighting|Storage / Shed|{Id(shed)}|2026-10-29|Due today",
                $"Tomorrow|{Id(tomorrow)}|Lighting|Storage / Shed|{Id(shed)}|2026-10-30|Due in 1 day",
                $"Next week|{Id(nextWeek)}|Lighting|Storage / Shed|{Id(shed)}|2026-11-05|Due in 7 days",
            ],
            report.Rows.Select(row => string.Join("|", row.Cells)));

        Assert.Equal(
            [true, false, false, false],
            report.Rows.Select(row => row.Emphasis == ReportRowEmphasis.Overdue));
    }

    [Theory]
    [InlineData(ReportKind.ItemsByContainer)]
    [InlineData(ReportKind.MaintenanceDue)]
    [InlineData(ReportKind.ExpiringSoon)]
    [InlineData(ReportKind.ItemResupply)]
    [InlineData(ReportKind.ConsumptionLog)]
    public async Task AllReports_MarkEveryColumnAsSortableWithExpectedSortKind(ReportKind kind)
    {
        InventoryReport report = await Db.ReportService.BuildAsync(kind, containerId: null);

        Assert.All(report.Columns, column => Assert.True(column.CanSort));

        ReportColumnSortKind[] expectedSortKinds = kind switch
        {
            ReportKind.ItemsByContainer =>
            [
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Numeric,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
            ],
            ReportKind.MaintenanceDue =>
            [
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Status,
            ],
            ReportKind.ExpiringSoon =>
            [
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Numeric,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Status,
            ],
            ReportKind.ItemResupply =>
            [
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Numeric,
                ReportColumnSortKind.Numeric,
                ReportColumnSortKind.Numeric,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
            ],
            ReportKind.ConsumptionLog =>
            [
                ReportColumnSortKind.DateTimeOffset,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Numeric,
                ReportColumnSortKind.Text,
                ReportColumnSortKind.Text,
            ],
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown report kind."),
        };

        Assert.Equal(
            expectedSortKinds,
            report.Columns.Select(column => column.EffectiveSortKind));
    }

    [Fact]
    public async Task MaintenanceDue_ExcludesItemsWithoutAMaintenanceDate()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Dated", box, maintenanceDate: Today);
        await Db.AddItemAsync("Undated", box);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.MaintenanceDue,
            containerId: null);

        Assert.Equal("Dated", Assert.Single(report.Rows).Cells[0]);
        Assert.DoesNotContain(report.Rows, row => row.Cells[0] == "Undated");
    }

    [Fact]
    public async Task ExpiringSoon_OrdersByDate_AndFormatsEachStatus()
    {
        Guid shelf = await Db.AddContainerAsync("Shelf", ReservedContainers.MainId);
        Guid expired = await Db.AddItemAsync("Expired", shelf, quantity: 2, expiryDate: new DateOnly(2026, 10, 27));
        Guid today = await Db.AddItemAsync("Today", shelf, quantity: 1.5, expiryDate: Today);
        Guid tomorrow = await Db.AddItemAsync("Tomorrow", shelf, quantity: 3, expiryDate: new DateOnly(2026, 10, 30));
        Guid nextWeek = await Db.AddItemAsync("Next week", shelf, quantity: 4, expiryDate: new DateOnly(2026, 11, 5));
        await Db.AddItemAsync("Undated", shelf, quantity: 9);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ExpiringSoon,
            containerId: null);

        Assert.Equal("Upcoming expiry", report.Title);
        Assert.Equal(
            ["Item", "Item ID", "Type", "Quantity", "Container", "Container ID", "Expiry date", "Status"],
            report.Columns.Select(column => column.Header));

        Assert.Equal(
            [
                $"Expired|{Id(expired)}|Canned Food|2|Storage / Shelf|{Id(shelf)}|2026-10-27|Expired 2 days ago",
                $"Today|{Id(today)}|Canned Food|1.5|Storage / Shelf|{Id(shelf)}|2026-10-29|Expires today",
                $"Tomorrow|{Id(tomorrow)}|Canned Food|3|Storage / Shelf|{Id(shelf)}|2026-10-30|Expires in 1 day",
                $"Next week|{Id(nextWeek)}|Canned Food|4|Storage / Shelf|{Id(shelf)}|2026-11-05|Expires in 7 days",
            ],
            report.Rows.Select(row => string.Join("|", row.Cells)));

        Assert.Equal(
            [true, false, false, false],
            report.Rows.Select(row => row.Emphasis == ReportRowEmphasis.Overdue));
    }

    [Fact]
    public async Task ItemsByContainer_OverTheRowCap_TruncatesAndSaysSoInTheScope()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await InsertItemsAsync(box, InventoryReportLimits.MaxRows + 1);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            box);

        Assert.Equal(InventoryReportLimits.MaxRows, report.Rows.Count);
        Assert.True(report.IsTruncated);
        Assert.Equal("Storage / Box (showing the first 10,000 rows)", report.Scope);
    }

    [Fact]
    public async Task BuildAsync_DoesNotModifyTheDatabase()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync(
            "Beans",
            box,
            quantity: 2.5,
            expiryDate: Today,
            maintenanceDate: Today);

        string beforeSnapshot = await DatabaseSnapshot.CaptureAsync(Db);
        byte[] beforeBytes = await ReadSharedAsync(Db.DatabasePath);
        int beforeItems = await Db.CountItemsAsync();
        int beforeContainers = await Db.CountContainersAsync();

        await Db.ReportService.BuildAsync(ReportKind.ItemsByContainer, null);
        await Db.ReportService.BuildAsync(ReportKind.MaintenanceDue, null);
        await Db.ReportService.BuildAsync(ReportKind.ExpiringSoon, null);

        Assert.Equal(beforeItems, await Db.CountItemsAsync());
        Assert.Equal(beforeContainers, await Db.CountContainersAsync());
        await DatabaseSnapshot.AssertUnchangedAsync(Db, beforeSnapshot);
        Assert.Equal(beforeBytes, await ReadSharedAsync(Db.DatabasePath));
    }

    [Fact]
    public async Task BuildAsync_WhileAnotherConnectionHoldsAWriteTransaction_CompletesWithoutTheWriterLock()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box);

        // Use the builder (and no pooling) so the writer's handle cannot
        // outlive this test in a pool that the test cleanup does not know about.
        string writerConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Db.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();

        await using SqliteConnection writer = new(writerConnectionString);
        await writer.OpenAsync();

        await ExecuteAsync(writer, "BEGIN IMMEDIATE;");
        await ExecuteAsync(
            writer,
            $"""
            INSERT INTO Containers (Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt)
            VALUES ('{FormatId(Guid.NewGuid())}', 'Concurrent', '{FormatId(TestInventory.BoxContainerTypeId)}',
                    '{FormatId(ReservedContainers.MainId)}', '{Clock.GetUtcNow():O}', '{Clock.GetUtcNow():O}');
            """);

        // A deferred read transaction must not need the writer slot the open
        // transaction already holds. Failing to take it would block for the
        // busy timeout and then throw.
        InventoryReport report = await Db.ReportService
            .BuildAsync(ReportKind.ItemsByContainer, containerId: null)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("Beans", Assert.Single(report.Rows).Cells[0]);

        // The writer still owns the transaction and can finish normally.
        await ExecuteAsync(writer, "COMMIT;");

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.True(await context.Containers.AnyAsync(container => container.Name == "Concurrent"));
    }

    [Fact]
    public async Task BuildAsync_WithAContainerChainDeeperThanThePathCap_TruncatesThePathAndStillReturnsRows()
    {
        const int depth = 1001;
        Guid leaf = await InsertContainerChainAsync(depth);
        await Db.AddItemAsync("Deep item", leaf);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemsByContainer,
            containerId: null);

        string path = Assert.Single(report.Rows).Cells[4];
        Assert.StartsWith("… / ", path);
        Assert.EndsWith("Level1001", path);
    }

    [Fact]
    public async Task Resupply_IncludesOnlyItemsBelowTheirMinimum()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);

        Guid below = await Db.AddItemAsync("Below", box, quantity: 2, minimumQuantity: 5);
        Guid equal = await Db.AddItemAsync("Equal", box, quantity: 5, minimumQuantity: 5);
        Guid above = await Db.AddItemAsync("Above", box, quantity: 6, minimumQuantity: 5);
        Guid noMinimum = await Db.AddItemAsync("No minimum", box, quantity: 0, minimumQuantity: 0);
        Guid depleted = await Db.AddItemAsync("Depleted", box, quantity: 0, minimumQuantity: 5);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            containerId: null);

        Assert.Equal(ReportKind.ItemResupply, report.Kind);
        Assert.Equal("Item resupply", report.Title);
        Assert.Equal("All containers", report.Scope);
        Assert.False(report.IsTruncated);

        Assert.Equal(
            ["Below", "Depleted"],
            report.Rows.Select(row => row.Cells[0]));
        Assert.Contains(report.Rows, row => row.Cells[0] == "Below" && row.Cells[1] == Id(below));
        Assert.DoesNotContain(report.Rows, row => row.Cells[0] == "Equal");
        Assert.DoesNotContain(report.Rows, row => row.Cells[0] == "Above");
        Assert.DoesNotContain(report.Rows, row => row.Cells[0] == "No minimum");
    }

    [Fact]
    public async Task Resupply_ExcludesContentItemsEvenWhenTheMinimumWasCrafted()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid noteId = await Db.AddItemAsync("A note", box, BuiltInTypes.NoteItemTypeId);
        Guid listId = await Db.AddItemAsync("A list", box, BuiltInTypes.ListItemTypeId);
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            box, "manual.txt", "text/plain", new MemoryStream(Encoding.UTF8.GetBytes("manual")));

        // The service rejects a non-zero minimum on a content item, but a crafted
        // or imported database can hold one. The report excludes content by kind.
        await Db.ExecuteSqlInterpolatedAsync(
            $"UPDATE Items SET MinimumQuantity = 5 WHERE Id = {noteId} OR Id = {listId} OR Id = {attachment.Id};");

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            containerId: null);

        Assert.Empty(report.Rows);
    }

    [Fact]
    public async Task Resupply_ScopedToASelectedContainer_IncludesDescendantsButNotSiblings()
    {
        Guid kitchen = await Db.AddContainerAsync("Kitchen", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", kitchen);
        Guid pantry = await Db.AddContainerAsync("Pantry", ReservedContainers.MainId);

        await Db.AddItemAsync("Rice", kitchen, quantity: 1, minimumQuantity: 5);
        await Db.AddItemAsync("Beans", shelf, quantity: 1, minimumQuantity: 5);
        await Db.AddItemAsync("Flour", pantry, quantity: 1, minimumQuantity: 5);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            kitchen);

        Assert.Equal("Storage / Kitchen", report.Scope);
        Assert.Equal(["Rice", "Beans"], report.Rows.Select(row => row.Cells[0]));
    }

    [Fact]
    public async Task Resupply_WithRootScope_ReportsTheWholeDatabase()
    {
        Guid kitchen = await Db.AddContainerAsync("Kitchen", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", kitchen);
        await Db.AddItemAsync("Rice", kitchen, quantity: 1, minimumQuantity: 5);
        await Db.AddItemAsync("Beans", shelf, quantity: 1, minimumQuantity: 5);
        await Db.AddItemAsync("Loose", ReservedContainers.UnallocatedId, quantity: 1, minimumQuantity: 5);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            ReservedContainers.RootId);

        Assert.Equal("All containers", report.Scope);
        Assert.Equal(["Rice", "Beans", "Loose"], report.Rows.Select(row => row.Cells[0]));
    }

    [Fact]
    public async Task Resupply_OrdersByContainerPathThenItemName()
    {
        Guid first = await Db.AddContainerAsync("First", ReservedContainers.MainId);
        Guid second = await Db.AddContainerAsync("Second", ReservedContainers.MainId);

        await Db.AddItemAsync("Zebra", first, quantity: 0, minimumQuantity: 10);
        await Db.AddItemAsync("Apple", first, quantity: 0, minimumQuantity: 10);
        await Db.AddItemAsync("Mango", second, quantity: 0, minimumQuantity: 10);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            containerId: null);

        Assert.Equal(
            ["Apple", "Zebra", "Mango"],
            report.Rows.Select(row => row.Cells[0]));
    }

    [Fact]
    public async Task Resupply_ReportsTheColumnsQuantityMinimumShortfallAndBothIds()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box, quantity: 2.5, minimumQuantity: 10);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            containerId: null);

        Assert.Equal(
            ["Item", "Item ID", "Type", "Quantity", "Minimum", "Shortfall", "Container", "Container ID"],
            report.Columns.Select(column => column.Header));
        Assert.Equal(
            [false, false, false, true, true, true, false, false],
            report.Columns.Select(column => column.IsNumeric));

        ReportRow row = Assert.Single(report.Rows);
        Assert.Equal(
            [
                "Beans",
                Id(beans),
                "Canned Food",
                "2.5",
                "10",
                "7.5",
                "Storage / Box",
                Id(box),
            ],
            row.Cells);
    }

    [Fact]
    public async Task Resupply_OverTheRowCap_TruncatesAndSaysSoInTheScope()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await InsertResupplyItemsAsync(box, InventoryReportLimits.MaxRows + 1);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            box);

        Assert.Equal(InventoryReportLimits.MaxRows, report.Rows.Count);
        Assert.True(report.IsTruncated);
        Assert.Equal("Storage / Box (showing the first 10,000 rows)", report.Scope);
    }

    [Fact]
    public async Task Resupply_AtExactlyTheRowCap_KeepsAllRowsAndDoesNotSuffixTheScope()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await InsertResupplyItemsAsync(box, InventoryReportLimits.MaxRows);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            box);

        Assert.Equal(InventoryReportLimits.MaxRows, report.Rows.Count);
        Assert.False(report.IsTruncated);
        Assert.Equal("Storage / Box", report.Scope);
    }

    [Fact]
    public async Task Resupply_WithAnUnknownContainer_ReturnsAnEmptyReportThatExplainsWhy()
    {
        Guid item = await Db.AddItemAsync("Beans", quantity: 1, minimumQuantity: 5);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ItemResupply,
            Guid.NewGuid());

        Assert.Empty(report.Rows);
        Assert.False(report.IsTruncated);
        Assert.Equal("The selected container no longer exists.", report.Scope);
        Assert.Equal(
            ["Item", "Item ID", "Type", "Quantity", "Minimum", "Shortfall", "Container", "Container ID"],
            report.Columns.Select(column => column.Header));
    }

    [Fact]
    public async Task Resupply_DoesNotModifyTheDatabase()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box, quantity: 1, minimumQuantity: 5);

        string beforeSnapshot = await DatabaseSnapshot.CaptureAsync(Db);
        byte[] beforeBytes = await ReadSharedAsync(Db.DatabasePath);
        int beforeItems = await Db.CountItemsAsync();
        int beforeContainers = await Db.CountContainersAsync();

        await Db.ReportService.BuildAsync(ReportKind.ItemResupply, null);

        Assert.Equal(beforeItems, await Db.CountItemsAsync());
        Assert.Equal(beforeContainers, await Db.CountContainersAsync());
        await DatabaseSnapshot.AssertUnchangedAsync(Db, beforeSnapshot);
        Assert.Equal(beforeBytes, await ReadSharedAsync(Db.DatabasePath));
    }

    [Fact]
    public async Task Resupply_WhileAnotherConnectionHoldsAWriteTransaction_CompletesWithoutTheWriterLock()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box, quantity: 1, minimumQuantity: 5);

        string writerConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Db.DatabasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            ForeignKeys = true,
            Pooling = false,
        }.ToString();

        await using SqliteConnection writer = new(writerConnectionString);
        await writer.OpenAsync();

        await ExecuteAsync(writer, "BEGIN IMMEDIATE;");
        await ExecuteAsync(
            writer,
            $"""
            INSERT INTO Containers (Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt)
            VALUES ('{FormatId(Guid.NewGuid())}', 'Concurrent', '{FormatId(TestInventory.BoxContainerTypeId)}',
                    '{FormatId(ReservedContainers.MainId)}', '{Clock.GetUtcNow():O}', '{Clock.GetUtcNow():O}');
            """);

        InventoryReport report = await Db.ReportService
            .BuildAsync(ReportKind.ItemResupply, containerId: null)
            .WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal("Beans", Assert.Single(report.Rows).Cells[0]);

        await ExecuteAsync(writer, "COMMIT;");

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.True(await context.Containers.AnyAsync(container => container.Name == "Concurrent"));
    }

    /// <summary>
    /// EF Core stores GUIDs as upper-case text, so raw SQL must use the same
    /// spelling or the foreign-key comparison is case-sensitive and fails.
    /// </summary>
    private static string FormatId(Guid id) => id.ToString().ToUpperInvariant();

    /// <summary>The lower-case text reports use for an id.</summary>
    private static string Id(Guid id) => id.ToString("D");

    private static async Task<byte[]> ReadSharedAsync(string path)
    {
        await using FileStream stream = new(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using MemoryStream buffer = new();
        await stream.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static async Task ExecuteAsync(SqliteConnection connection, string sql)
    {
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Inserts a chain of ordinary containers straight into the table. The
    /// service path cap is 1,000, so going 1,001 deep would be prohibitively slow
    /// through the per-node service.
    /// </summary>
    private async Task<Guid> InsertContainerChainAsync(int depth)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        string timestamp = now.ToString("O", CultureInfo.InvariantCulture);

        Guid parent = ReservedContainers.MainId;
        Guid leaf = parent;

        const int batchSize = 250;

        for (int start = 1; start <= depth; start += batchSize)
        {
            StringBuilder sql = new(
                "INSERT INTO Containers (Id, Name, ContainerTypeId, ParentContainerId, CreatedAt, UpdatedAt) VALUES ");

            int end = Math.Min(start + batchSize - 1, depth);
            List<Guid> ids = [];

            for (int index = start; index <= end; index++)
            {
                Guid id = Guid.NewGuid();
                ids.Add(id);

                if (index > start)
                {
                    sql.Append(',');
                }

                sql.Append(CultureInfo.InvariantCulture,
                    $"('{FormatId(id)}', 'Level{index:D4}', '{FormatId(TestInventory.BoxContainerTypeId)}', '{FormatId(parent)}', '{timestamp}', '{timestamp}')");

                parent = id;
            }

            sql.Append(';');
            await Db.ExecuteSqlAsync(sql.ToString());
            leaf = ids[^1];
        }

        return leaf;
    }

    private async Task InsertItemsAsync(Guid containerId, int count)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        string timestamp = now.ToString("O", CultureInfo.InvariantCulture);

        const int batchSize = 1000;

        for (int start = 0; start < count; start += batchSize)
        {
            StringBuilder sql = new(
                "INSERT INTO Items (Id, Name, ItemTypeId, ContainerId, Quantity, ExpiryDate, MaintenanceDate, CreatedAt, UpdatedAt) VALUES ");

            int end = Math.Min(start + batchSize, count);

            for (int index = start; index < end; index++)
            {
                if (index > start)
                {
                    sql.Append(',');
                }

                sql.Append(CultureInfo.InvariantCulture,
                    $"('{FormatId(Guid.NewGuid())}', 'Item {index:D5}', '{FormatId(TestInventory.CannedFoodTypeId)}', '{FormatId(containerId)}', 1, NULL, NULL, '{timestamp}', '{timestamp}')");
            }

            sql.Append(';');
            await Db.ExecuteSqlAsync(sql.ToString());
        }
    }

    private async Task InsertResupplyItemsAsync(Guid containerId, int count)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        string timestamp = now.ToString("O", CultureInfo.InvariantCulture);

        const int batchSize = 1000;

        for (int start = 0; start < count; start += batchSize)
        {
            StringBuilder sql = new(
                "INSERT INTO Items (Id, Name, ItemTypeId, ContainerId, Quantity, MinimumQuantity, ExpiryDate, MaintenanceDate, CreatedAt, UpdatedAt) VALUES ");

            int end = Math.Min(start + batchSize, count);

            for (int index = start; index < end; index++)
            {
                if (index > start)
                {
                    sql.Append(',');
                }

                sql.Append(CultureInfo.InvariantCulture,
                    $"('{FormatId(Guid.NewGuid())}', 'Item {index:D5}', '{FormatId(TestInventory.CannedFoodTypeId)}', '{FormatId(containerId)}', 1, 2, NULL, NULL, '{timestamp}', '{timestamp}')");
            }

            sql.Append(';');
            await Db.ExecuteSqlAsync(sql.ToString());
        }
    }

    [Fact]
    public async Task ConsumptionLog_ReturnsNewestFirstAndIgnoresTheContainerScope()
    {
        Guid firstContainer = await Db.AddContainerAsync("First", ReservedContainers.MainId);
        Guid secondContainer = await Db.AddContainerAsync("Second", ReservedContainers.MainId);
        Guid firstItem = await Db.AddItemAsync("Beans", firstContainer, quantity: 10);
        Guid secondItem = await Db.AddItemAsync("Rice", secondContainer, quantity: 10);

        Clock.Advance(TimeSpan.FromHours(1));
        await Db.Inventory.ConsumeItemAsync(firstItem, 2.5);
        DateTimeOffset firstConsumed = Clock.GetUtcNow();

        Clock.Advance(TimeSpan.FromHours(2));
        await Db.Inventory.ConsumeItemAsync(secondItem, 1.25);
        DateTimeOffset secondConsumed = Clock.GetUtcNow();

        InventoryReport scoped = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            firstContainer);
        InventoryReport global = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.Equal(ReportKind.ConsumptionLog, scoped.Kind);
        Assert.Equal("Consumption log", scoped.Title);
        Assert.Equal("All consumption history", scoped.Scope);
        Assert.False(scoped.IsTruncated);
        Assert.Equal(Clock.GetUtcNow(), scoped.GeneratedAt);
        Assert.Equal(
            ["Consumed at", "Item", "Item ID", "Type", "Quantity", "Container", "Container ID"],
            scoped.Columns.Select(column => column.Header));
        Assert.Equal(
            [false, false, false, false, true, false, false],
            scoped.Columns.Select(column => column.IsNumeric));

        // The container argument is ignored: the log is global history.
        Assert.Equal(
            global.Rows.Select(row => string.Join("|", row.Cells)),
            scoped.Rows.Select(row => string.Join("|", row.Cells)));

        Assert.Equal(2, scoped.Rows.Count);
        Assert.Equal("Rice", scoped.Rows[0].Cells[1]);
        Assert.Equal("Beans", scoped.Rows[1].Cells[1]);
        Assert.Equal(FormatLocal(secondConsumed), scoped.Rows[0].Cells[0]);
        Assert.Equal(FormatLocal(firstConsumed), scoped.Rows[1].Cells[0]);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2} [+-]\d{2}:\d{2}$", scoped.Rows[0].Cells[0]);
        Assert.True(
            string.CompareOrdinal(scoped.Rows[0].Cells[0], scoped.Rows[1].Cells[0]) > 0,
            "The newest consumed time must sort after the older one.");

        Assert.Equal(Id(firstItem), scoped.Rows[1].Cells[2]);
        Assert.Equal(Id(secondItem), scoped.Rows[0].Cells[2]);
        Assert.Equal("2.5", scoped.Rows[1].Cells[4]);
        Assert.Equal("1.25", scoped.Rows[0].Cells[4]);
        Assert.Equal("First", scoped.Rows[1].Cells[5]);
        Assert.Equal("Second", scoped.Rows[0].Cells[5]);
        Assert.Equal(Id(firstContainer), scoped.Rows[1].Cells[6]);
        Assert.Equal(Id(secondContainer), scoped.Rows[0].Cells[6]);
    }

    [Fact]
    public async Task ConsumptionLog_WithEqualTimestamps_OrdersTheNewestInsertedFirst()
    {
        Guid firstItem = await Db.AddItemAsync("Beans", quantity: 10);
        Guid secondItem = await Db.AddItemAsync("Rice", quantity: 10);

        await Db.Inventory.ConsumeItemAsync(firstItem, 1);
        await Db.Inventory.ConsumeItemAsync(secondItem, 2);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.Equal(2, report.Rows.Count);
        Assert.Equal("Rice", report.Rows[0].Cells[1]);
        Assert.Equal("Beans", report.Rows[1].Cells[1]);
    }

    [Fact]
    public async Task ConsumptionLog_FormatsQuantityInvariantly()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 10);
        await Db.Inventory.ConsumeItemAsync(itemId, 1.25);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.Equal("1.25", Assert.Single(report.Rows).Cells[4]);
    }

    [Fact]
    public async Task ConsumptionLog_ShowsASmallConsumedQuantityWithoutRoundingToZero()
    {
        // The service's delete epsilon is 1e-9, so a real consumed amount such as
        // 0.0004 must not be formatted as zero in the report.
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 10);
        await Db.Inventory.ConsumeItemAsync(itemId, 0.0004);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.Equal("0.0004", Assert.Single(report.Rows).Cells[4]);
    }

    [Fact]
    public async Task ConsumptionLog_BoundsAndSanitisesOversizedSnapshotNames()
    {
        // SQLite does not enforce the migration's maxLength. A crafted row with
        // oversized names and a control character must neither amplify memory nor
        // carry an escape into the report.
        string longItemName = "bad\u0007" + new string('i', 10_000);
        string longTypeName = "bad\u0007" + new string('t', 10_000);
        string longContainerName = "bad\u0007" + new string('c', 10_000);

        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ConsumptionLogEntries
                (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
            VALUES
                ({Guid.NewGuid()}, {longItemName}, {longTypeName}, {Guid.NewGuid()},
                 {longContainerName}, 1, {Clock.GetUtcNow()});
            """);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        ReportRow row = Assert.Single(report.Rows);
        Assert.Equal(NameRules.MaxNodeNameLength, row.Cells[1].Length);
        Assert.Equal(NameRules.MaxTypeNameLength, row.Cells[3].Length);
        Assert.Equal(NameRules.MaxNodeNameLength, row.Cells[5].Length);
        Assert.StartsWith("bad\uFFFD", row.Cells[1], StringComparison.Ordinal);
        Assert.StartsWith("bad\uFFFD", row.Cells[3], StringComparison.Ordinal);
        Assert.StartsWith("bad\uFFFD", row.Cells[5], StringComparison.Ordinal);
        Assert.DoesNotContain('\u0007', row.Cells[1]);
        Assert.DoesNotContain('\u0007', row.Cells[3]);
        Assert.DoesNotContain('\u0007', row.Cells[5]);
    }

    [Fact]
    public async Task ConsumptionLog_OverTheRowCap_TruncatesAndSaysSoInTheScope()
    {
        await InsertConsumptionEntriesAsync(InventoryReportLimits.MaxRows + 1);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.True(report.IsTruncated);
        Assert.Equal(InventoryReportLimits.MaxRows, report.Rows.Count);
        Assert.Equal(
            "All consumption history (showing the first 10,000 rows)",
            report.Scope);
    }

    [Fact]
    public async Task ConsumptionLog_AtExactlyTheRowCap_KeepsTheNewestRowsAndOmitsTheOldest()
    {
        await InsertConsumptionEntriesAsync(InventoryReportLimits.MaxRows + 1);

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.True(report.IsTruncated);
        Assert.Equal(InventoryReportLimits.MaxRows, report.Rows.Count);

        // InsertConsumptionEntriesAsync writes "Item 00000" first and "Item 10000"
        // last, and the report keeps the newest ids. The boundary row is the one
        // row the cap drops, so the newest ten thousand remain and the suffix
        // states the truncation.
        Assert.Equal("Item 10000", report.Rows[0].Cells[1]);
        Assert.Equal("Item 00001", report.Rows[^1].Cells[1]);
        Assert.DoesNotContain(report.Rows, row => row.Cells[1] == "Item 00000");
        Assert.Equal(
            "All consumption history (showing the first 10,000 rows)",
            report.Scope);
    }

    [Fact]
    public async Task ConsumptionLog_WithOutOfOrderTimestamps_FollowsAppendOrderAndKeepsTheDateSortable()
    {
        // The clock moved backwards while the entries were written. The report's
        // documented order is append order (newest database id first), not the
        // timestamp, so the last row appended leads even though its time is
        // earlier than the row below it.
        DateTimeOffset now = Clock.GetUtcNow();
        await InsertConsumptionEntryAsync("First appended", now.AddHours(2));
        await InsertConsumptionEntryAsync("Second appended", now.AddHours(-1));
        await InsertConsumptionEntryAsync("Third appended", now.AddHours(1));

        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.Equal(
            ["Third appended", "Second appended", "First appended"],
            report.Rows.Select(row => row.Cells[1]));
        Assert.Equal(
            [
                FormatLocal(now.AddHours(1)),
                FormatLocal(now.AddHours(-1)),
                FormatLocal(now.AddHours(2)),
            ],
            report.Rows.Select(row => row.Cells[0]));

        // The printed time can be out of order, so the client-side sort must
        // remain available on the date column.
        Assert.True(report.Columns[0].CanSort);
    }

    [Fact]
    public async Task ConsumptionLog_WithNoEntries_IsEmptyButKeepsItsColumns()
    {
        InventoryReport report = await Db.ReportService.BuildAsync(
            ReportKind.ConsumptionLog,
            containerId: null);

        Assert.Empty(report.Rows);
        Assert.False(report.IsTruncated);
        Assert.Equal("All consumption history", report.Scope);
        Assert.Equal(
            ["Consumed at", "Item", "Item ID", "Type", "Quantity", "Container", "Container ID"],
            report.Columns.Select(column => column.Header));
    }

    [Fact]
    public async Task ConsumptionLog_DoesNotModifyTheDatabase()
    {
        Guid itemId = await Db.AddItemAsync("Beans", quantity: 10);
        await Db.Inventory.ConsumeItemAsync(itemId, 2.5);

        string beforeSnapshot = await DatabaseSnapshot.CaptureAsync(Db);
        byte[] beforeBytes = await ReadSharedAsync(Db.DatabasePath);
        int beforeEntries = await CountConsumptionEntriesAsync();

        await Db.ReportService.BuildAsync(ReportKind.ConsumptionLog, containerId: null);

        Assert.Equal(beforeEntries, await CountConsumptionEntriesAsync());
        await DatabaseSnapshot.AssertUnchangedAsync(Db, beforeSnapshot);
        Assert.Equal(beforeBytes, await ReadSharedAsync(Db.DatabasePath));
    }

    /// <summary>
    /// The service formats <c>ConsumedAt</c> with <c>ToLocalTime()</c> and the
    /// local UTC offset, so the expected text must be computed the same way or the
    /// test would depend on the machine's time zone. The offset is what makes a
    /// repeated wall-clock minute during a daylight-saving fold unambiguous; a
    /// fold-specific assertion would need a fixed time zone, which the formatter
    /// does not take.
    /// </summary>
    private static string FormatLocal(DateTimeOffset value) =>
        value.ToLocalTime().ToString("yyyy-MM-dd HH:mm zzz", CultureInfo.InvariantCulture);

    private async Task<int> CountConsumptionEntriesAsync()
    {
        await using var context = await Db.CreateContextAsync();
        return await context.ConsumptionLogEntries.CountAsync();
    }

    private async Task InsertConsumptionEntryAsync(string itemName, DateTimeOffset consumedAt)
    {
        await Db.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO ConsumptionLogEntries
                (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt)
            VALUES
                ({Guid.NewGuid()}, {itemName}, {"Canned Food"}, {Guid.NewGuid()},
                 {"Pantry"}, {1}, {consumedAt});
            """);
    }

    private async Task InsertConsumptionEntriesAsync(int count)
    {
        DateTimeOffset now = Clock.GetUtcNow();
        string timestamp = now.ToString("O", CultureInfo.InvariantCulture);

        const int batchSize = 1000;

        for (int start = 0; start < count; start += batchSize)
        {
            StringBuilder sql = new(
                "INSERT INTO ConsumptionLogEntries (ItemId, ItemName, TypeName, ContainerId, ContainerName, Quantity, ConsumedAt) VALUES ");

            int end = Math.Min(start + batchSize, count);

            for (int index = start; index < end; index++)
            {
                if (index > start)
                {
                    sql.Append(',');
                }

                sql.Append(CultureInfo.InvariantCulture,
                    $"('{FormatId(Guid.NewGuid())}', 'Item {index:D5}', 'Canned Food', '{FormatId(Guid.NewGuid())}', 'Pantry', 1, '{timestamp}')");
            }

            sql.Append(';');
            await Db.ExecuteSqlAsync(sql.ToString());
        }
    }
}
