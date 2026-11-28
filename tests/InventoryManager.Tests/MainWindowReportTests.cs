using InventoryManager.Core.Domain;
using InventoryManager.Core.Reports;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Shell wiring for the read-only reports: command availability and the scope
/// the active selection gives the Reports window.
/// </summary>
public sealed class MainWindowReportTests : ViewModelTest
{
    [Fact]
    public void ReportCommands_WithoutADatabase_AreDisabled()
    {
        Assert.False(App.ViewModel.HasDatabase);
        Assert.False(App.ViewModel.OpenItemsReportCommand.CanExecute(null));
        Assert.False(App.ViewModel.OpenMaintenanceReportCommand.CanExecute(null));
        Assert.False(App.ViewModel.OpenExpiryReportCommand.CanExecute(null));
        Assert.False(App.ViewModel.OpenResupplyReportCommand.CanExecute(null));
        Assert.False(App.ViewModel.OpenConsumptionReportCommand.CanExecute(null));
    }

    [Fact]
    public async Task ReportCommands_WithADatabase_AreEnabled()
    {
        await App.InitializeAsync();

        Assert.True(App.ViewModel.OpenItemsReportCommand.CanExecute(null));
        Assert.True(App.ViewModel.OpenMaintenanceReportCommand.CanExecute(null));
        Assert.True(App.ViewModel.OpenExpiryReportCommand.CanExecute(null));
        Assert.True(App.ViewModel.OpenResupplyReportCommand.CanExecute(null));
        Assert.True(App.ViewModel.OpenConsumptionReportCommand.CanExecute(null));
    }

    [Fact]
    public void ChangingHasDatabase_NotifiesTheResupplyReportCommandCanExecuteChanged()
    {
        int notifications = 0;
        EventHandler handler = (_, _) => notifications++;

        App.ViewModel.OpenResupplyReportCommand.CanExecuteChanged += handler;

        try
        {
            App.ViewModel.HasDatabase = true;
            Assert.True(notifications > 0);

            notifications = 0;
            App.ViewModel.HasDatabase = false;
            Assert.True(notifications > 0);
        }
        finally
        {
            App.ViewModel.OpenResupplyReportCommand.CanExecuteChanged -= handler;
        }
    }

    [Fact]
    public async Task EachReportCommand_OpensTheDialogWithItsOwnKind()
    {
        await App.InitializeAsync();
        List<(ReportKind Kind, string Title)> shown = [];
        App.Dialogs.OnShowReports = async reports =>
        {
            await WaitForReportAsync(reports);
            shown.Add((reports.SelectedReport!.Kind, reports.Title));
        };

        await App.ViewModel.OpenItemsReportCommand.ExecuteAsync(null);
        await App.ViewModel.OpenMaintenanceReportCommand.ExecuteAsync(null);
        await App.ViewModel.OpenExpiryReportCommand.ExecuteAsync(null);
        await App.ViewModel.OpenResupplyReportCommand.ExecuteAsync(null);
        await App.ViewModel.OpenConsumptionReportCommand.ExecuteAsync(null);

        Assert.Equal(
            [
                (ReportKind.ItemsByContainer, "Items by container"),
                (ReportKind.MaintenanceDue, "Upcoming maintenance"),
                (ReportKind.ExpiringSoon, "Upcoming expiry"),
                (ReportKind.ItemResupply, "Item resupply"),
                (ReportKind.ConsumptionLog, "Consumption log"),
            ],
            shown);
        Assert.Equal(5, App.Dialogs.Reports.Count);
    }

    [Fact]
    public async Task OpeningAReport_WithoutASelection_UsesTheWholeDatabase()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", box);
        await App.InitializeAsync();

        ReportsViewModel reports = await ShowItemsReportAsync();

        Assert.Equal("All containers", reports.Scope);
        Assert.Single(reports.Rows);
    }

    [Fact]
    public async Task OpeningAReport_WithAContainerSelected_UsesThatSubtree()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid shelf = await Db.AddContainerAsync("Shelf", box);
        await Db.AddItemAsync("Beans", shelf);
        await Db.AddItemAsync("Flour", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        await TestApp.ExpandAsync(boxNode);
        await App.SelectAsync(box, "Box");

        ReportsViewModel reports = await ShowItemsReportAsync();

        Assert.Equal("Storage / Box", reports.Scope);
        Assert.Equal("Beans", Assert.Single(reports.Rows).Cells[0].Text);
    }

    [Fact]
    public async Task OpeningAReport_WithAnItemSelected_UsesItsParentContainer()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        await Db.AddItemAsync("Flour", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(main);
        InventoryNodeViewModel boxNode = App.FindNode(box)!;
        await TestApp.ExpandAsync(boxNode);
        await App.SelectAsync(beans, "Beans");

        ReportsViewModel reports = await ShowItemsReportAsync();

        Assert.Equal("Storage / Box", reports.Scope);
        Assert.Equal("Beans", Assert.Single(reports.Rows).Cells[0].Text);
    }

    [Fact]
    public async Task OpeningAReport_WithAPlaceholderSelected_FallsBackToItsVisibleParent()
    {
        await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        await App.InitializeAsync();

        InventoryNodeViewModel main = App.FindNode(ReservedContainers.MainId)!;
        InventoryNodeViewModel placeholder = Assert.Single(
            main.Children,
            child => child.IsPlaceholder);

        App.ViewModel.SelectedNode = placeholder;

        ReportsViewModel reports = await ShowItemsReportAsync();

        Assert.Equal("Storage", reports.Scope);
    }

    private async Task<ReportsViewModel> ShowItemsReportAsync()
    {
        ReportsViewModel? shown = null;
        App.Dialogs.OnShowReports = async reports =>
        {
            shown = reports;
            await WaitForReportAsync(reports);
        };

        await App.ViewModel.OpenItemsReportCommand.ExecuteAsync(null);

        return shown
            ?? throw new InvalidOperationException("The Reports window was not opened.");
    }

    private static Task WaitForReportAsync(ReportsViewModel reports) =>
        TestApp.WaitForPropertyAsync(
            reports,
            nameof(reports.IsLoading),
            () => !reports.IsLoading);
}
