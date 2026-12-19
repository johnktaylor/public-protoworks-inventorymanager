using System.Collections;
using System.Text;
using System.Text.RegularExpressions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Reports;
using InventoryManager.Data.Infrastructure;
using InventoryManager.Services;
using InventoryManager.Tests.Support;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The real Skia PDF writer: valid output, pagination, fallback text, the
/// destination guard, and atomic replacement. Files live in a per-test
/// temporary directory and nothing here touches an inventory database.
/// </summary>
[Collection("Real file tests")]
public sealed partial class SkiaReportPdfExporterTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "inventorymanager-report-pdf",
        Guid.NewGuid().ToString("N"));

    private readonly SkiaReportPdfExporter _exporter = new();

    public Task InitializeAsync()
    {
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        try
        {
            if (Directory.Exists(_directory))
            {
                Directory.Delete(_directory, recursive: true);
            }
        }
        catch (IOException)
        {
            // A leftover temp directory is not a test failure.
        }
        catch (UnauthorizedAccessException)
        {
            // Same.
        }

        return Task.CompletedTask;
    }

    [Fact]
    public async Task Export_WritesANonEmptyPdf()
    {
        string destination = Path.Combine(_directory, "report.pdf");
        InventoryReport report = ReportData.Create(
            rows:
            [
                ReportData.ItemRow("Beans", "Canned Food", "2", "Home / Pantry"),
                ReportData.ItemRow("Lamp", "Lighting", "1", "Home / Shed"),
            ]);

        await _exporter.ExportAsync(report, destination, null, []);

        byte[] bytes = await File.ReadAllBytesAsync(destination);
        Assert.True(bytes.Length > 0);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
    }

    [Fact]
    public async Task Export_WithAMaintenanceReport_WritesAValidPdf()
    {
        // The maintenance layout's "Maintenance date" header is wider than its
        // column, so this exercises DrawTableHeader's FitHeader path. The PDF's
        // text is compressed, so the header fit itself is not asserted here;
        // the smoke check is that the seven-column page still renders.
        string destination = Path.Combine(_directory, "maintenance.pdf");
        InventoryReport report = ReportData.Create(
            ReportKind.MaintenanceDue,
            rows:
            [
                ReportData.MaintenanceRow("Beans", "Canned Food", "Home / Pantry", "2026-11-10", "Due soon"),
                ReportData.OverdueMaintenanceRow("Lamp", "Lighting", "Home / Shed", "2026-10-01", "Overdue"),
            ]);

        await _exporter.ExportAsync(report, destination, null, []);

        byte[] bytes = await File.ReadAllBytesAsync(destination);
        Assert.True(bytes.Length > 0);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        Assert.True(CountPages(destination) >= 1);
    }

    [Fact]
    public async Task Export_WithAnEmptyReport_StillWritesAValidPdf()
    {
        string destination = Path.Combine(_directory, "empty.pdf");

        await _exporter.ExportAsync(ReportData.Create(), destination, null, []);

        byte[] bytes = await File.ReadAllBytesAsync(destination);
        Assert.True(bytes.Length > 0);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
    }

    [Fact]
    public async Task Export_WithEnoughRows_WritesMoreThanOnePage()
    {
        string destination = Path.Combine(_directory, "paged.pdf");
        InventoryReport report = ReportData.Create(
            rows: Enumerable.Range(1, 300)
                .Select(index => ReportData.ItemRow(
                    $"Item {index}",
                    "Canned Food",
                    index.ToString(),
                    "Home / Pantry"))
                .ToList());

        await _exporter.ExportAsync(report, destination, null, []);

        Assert.True(
            CountPages(destination) > 1,
            $"Expected more than one page, found {CountPages(destination)}.");
    }

    [Fact]
    public async Task Export_WithAnUnbrokenWordAndAVeryLongPath_WritesWithoutThrowing()
    {
        string destination = Path.Combine(_directory, "long.pdf");
        string longWord = new('W', 5_000);
        string longPath = string.Join(" / ", Enumerable.Repeat("VeryLongContainerName", 300));

        InventoryReport report = ReportData.Create(
            scope: longPath,
            rows:
            [
                ReportData.ItemRow(longWord, "Canned Food", "1", longPath),
                ReportData.ItemRow("Beans", "Canned Food", "1", longPath),
            ]);

        await _exporter.ExportAsync(report, destination, null, []);

        Assert.True(new FileInfo(destination).Length > 0);
        Assert.True(CountPages(destination) >= 1);
    }

    [Fact]
    public async Task Export_WithAThousandSegmentScope_WritesWithoutThrowing()
    {
        // The header caps its wrapped scope at a few lines, so the maximum
        // reported path depth must not throw or push the table off the page.
        string destination = Path.Combine(_directory, "deep-scope.pdf");
        string scope = string.Join(
            " / ",
            Enumerable.Range(1, 1_000).Select(index => $"Level{index:D4}"));

        InventoryReport report = ReportData.Create(
            scope: scope,
            rows:
            [
                ReportData.ItemRow("Beans", "Canned Food", "1", scope),
                ReportData.ItemRow("Rice", "Canned Food", "2", scope),
            ]);

        await _exporter.ExportAsync(report, destination, null, []);

        byte[] bytes = await File.ReadAllBytesAsync(destination);
        Assert.True(bytes.Length > 0);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        Assert.True(CountPages(destination) >= 1);
    }

    [Fact]
    public async Task Export_WithNonLatinNames_WritesWithoutThrowing()
    {
        string destination = Path.Combine(_directory, "unicode.pdf");
        InventoryReport report = ReportData.Create(
            scope: "Καφές / 缶詰",
            rows:
            [
                ReportData.ItemRow("缶詰", "Canned Food", "2", "Καφές / 缶詰"),
                ReportData.ItemRow("Καφές", "Beverages and Water", "1", "Καφές / 缶詰"),
            ]);

        await _exporter.ExportAsync(report, destination, null, []);

        Assert.True(new FileInfo(destination).Length > 0);
    }

    [Theory]
    [InlineData("settings")]
    [InlineData("active")]
    [InlineData("recent")]
    [InlineData("wal")]
    [InlineData("shm")]
    [InlineData("journal")]
    [InlineData("backup")]
    [InlineData("directory")]
    [InlineData("existing-database")]
    public async Task Export_ToAProtectedDestination_IsRejectedWithoutWritingAnything(string kind)
    {
        string activeDatabase = Path.Combine(_directory, "active.db");
        string recentDatabase = Path.Combine(_directory, "recent.db");
        string existingDatabase = Path.Combine(_directory, "other.db");
        string subdirectory = Path.Combine(_directory, "subdir");

        string destination = kind switch
        {
            "settings" => InventoryManagerPaths.SettingsPath,
            "active" => activeDatabase,
            "recent" => recentDatabase,
            "wal" => activeDatabase + "-wal",
            "shm" => activeDatabase + "-shm",
            "journal" => activeDatabase + "-journal",
            "backup" => activeDatabase + ".bak-20260101000000000",
            "directory" => subdirectory,
            "existing-database" => existingDatabase,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unknown guard case."),
        };

        if (kind == "directory")
        {
            Directory.CreateDirectory(subdirectory);
        }
        else if (kind == "existing-database")
        {
            await File.WriteAllTextAsync(existingDatabase, "not a report");
        }

        await Assert.ThrowsAsync<InventoryRuleException>(() =>
            _exporter.ExportAsync(
                ReportData.Create(),
                destination,
                activeDatabase,
                [recentDatabase]));

        Assert.Empty(Directory.GetFiles(_directory, "*.tmp-*"));

        if (kind == "directory")
        {
            Assert.True(Directory.Exists(subdirectory));
        }
        else if (kind == "existing-database")
        {
            Assert.Equal("not a report", await File.ReadAllTextAsync(existingDatabase));
        }
        else if (kind != "settings")
        {
            Assert.False(File.Exists(destination));
            Assert.False(Directory.Exists(destination));
        }
    }

    [Fact]
    public async Task Export_WhenTheDestinationChangesWhileRendering_LeavesNoTemporaryFileBehind()
    {
        string destination = Path.Combine(_directory, "replaced.pdf");
        InventoryReport report = ReportData.Create(
            rows:
            [
                ReportData.ItemRow("Beans", "Canned Food", "1", "Home"),
                ReportData.ItemRow("Rice", "Canned Food", "1", "Home"),
            ]);
        report = report with
        {
            Rows = new DirectoryCreatingRowList(report.Rows, destination, triggerIndex: 1),
        };

        try
        {
            await Assert.ThrowsAsync<InventoryRuleException>(() =>
                _exporter.ExportAsync(report, destination, null, []));

            // The competing writer's directory is the only thing there; the
            // exporter's temporary PDF was cleaned up and nothing was moved over it.
            Assert.True(Directory.Exists(destination));
            Assert.Empty(Directory.GetFiles(_directory, "*.tmp-*"));
        }
        finally
        {
            if (Directory.Exists(destination))
            {
                Directory.Delete(destination);
            }
        }
    }

    [Fact]
    public async Task Export_ReplacesAnExistingPdfWithoutLeavingTemporaryFiles()
    {
        string destination = Path.Combine(_directory, "replace.pdf");
        await File.WriteAllTextAsync(destination, "OLD CONTENT");

        await _exporter.ExportAsync(ReportData.Create(), destination, null, []);

        byte[] bytes = await File.ReadAllBytesAsync(destination);
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(bytes, 0, 5));
        Assert.DoesNotContain("OLD CONTENT", Encoding.ASCII.GetString(bytes));
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp-*"));
    }

    [GeneratedRegex(@"/Type\s*/Page[^s]")]
    private static partial Regex PdfPageObjectRegex();

    private static int CountPages(string path)
    {
        string text = File.ReadAllText(path, Encoding.Latin1);
        return PdfPageObjectRegex().Count(text);
    }

    /// <summary>
    /// Plays the part of another process that replaces the destination with a
    /// directory while the PDF is being rendered, so the exporter's second guard
    /// runs after the temporary file already exists.
    /// </summary>
    private sealed class DirectoryCreatingRowList : IReadOnlyList<ReportRow>
    {
        private readonly IReadOnlyList<ReportRow> _rows;
        private readonly string _destination;
        private readonly int _triggerIndex;

        public DirectoryCreatingRowList(
            IReadOnlyList<ReportRow> rows,
            string destination,
            int triggerIndex)
        {
            _rows = rows;
            _destination = destination;
            _triggerIndex = triggerIndex;
        }

        public int Count => _rows.Count;

        public ReportRow this[int index]
        {
            get
            {
                if (index == _triggerIndex)
                {
                    Directory.CreateDirectory(_destination);
                }

                return _rows[index];
            }
        }

        public IEnumerator<ReportRow> GetEnumerator() => _rows.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
