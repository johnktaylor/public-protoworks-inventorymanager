using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Window-level regressions for the consume dialog: the quantity input must
/// render the precision the service uses, and closing the dialog with Escape or
/// the title bar must return no amount so the shell never consumes.
/// </summary>
[Collection("Headless UI tests")]
public sealed class ConsumeItemWindowHeadlessTests
{
    [AvaloniaFact]
    public void QuantityInput_RendersAFractionalRemainderWithoutLosingPrecision()
    {
        ConsumeItemViewModel viewModel = new("Beans", 0.0004);
        ConsumeItemWindow window = new() { DataContext = viewModel };

        try
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            NumericUpDown quantity = window.GetVisualDescendants()
                .OfType<NumericUpDown>()
                .Single(control => AutomationProperties.GetName(control) == "Quantity to consume");
            TextBox textBox = quantity.GetVisualDescendants().OfType<TextBox>().Single();

            // Format the expected value independently of the control so a
            // "0.###" FormatString cannot round 0.0004 down to "0".
            string expected = 0.0004m.ToString("0.#########", CultureInfo.CurrentCulture);

            Assert.Equal(expected, quantity.Text);
            Assert.Equal(expected, textBox.Text);
        }
        finally
        {
            if (window.IsVisible)
            {
                window.Close();
            }
        }
    }

    [AvaloniaFact]
    public async Task Escape_ClosesTheDialogWithoutAResultAndTheShellDoesNotConsume()
    {
        await AssertClosingWithoutConsumingAsync(window =>
        {
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        });
    }

    [AvaloniaFact]
    public async Task TitleBarClose_ClosesTheDialogWithoutAResultAndTheShellDoesNotConsume()
    {
        await AssertClosingWithoutConsumingAsync(window => window.Close());
    }

    /// <summary>
    /// Opens the real dialog through the shell's consume command, applies the
    /// supplied close gesture, and proves the item and consumption log are
    /// untouched. A real window is used so the Escape and title-bar paths are
    /// the ones the user takes, not a hand-set null result.
    /// </summary>
    private static async Task AssertClosingWithoutConsumingAsync(Action<ConsumeItemWindow> close)
    {
        await using TestApp app = await TestApp.CreateAsync();
        Guid itemId = await app.Database.AddItemAsync("Beans", quantity: 10);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        InventoryNodeViewModel unallocated = app.FindNode(ReservedContainers.UnallocatedId)!;
        await harness.ExpandAsync(unallocated);
        await harness.SelectAsync(app, app.FindNode(itemId)!, "Beans");

        app.Dialogs.OnShowConsumeItem = dialog =>
        {
            ConsumeItemWindow window = new() { DataContext = dialog };
            dialog.CloseRequested += () =>
            {
                if (window.IsVisible)
                {
                    window.Close();
                }
            };

            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();

            close(window);

            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();

            Assert.Null(dialog.Result);
            Assert.False(window.IsVisible);

            return Task.FromResult(dialog.Result);
        };

        await app.ViewModel.ConsumeCommand.ExecuteAsync(null);

        NodeDetails after = await app.Database.GetNodeAsync(itemId);
        Assert.Equal(10, after.Quantity);

        await using InventoryDbContext context = await app.Database.CreateContextAsync();
        Assert.Equal(0, await context.ConsumptionLogEntries.CountAsync());
    }
}
