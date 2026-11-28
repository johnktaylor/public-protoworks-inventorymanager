using System.Globalization;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The consume prompt's validation. It must never hand the shell an amount the
/// service would reject, and its default must be an amount the item can satisfy.
/// </summary>
public sealed class ConsumeItemViewModelTests
{
    [Fact]
    public void Constructor_WithAQuantityAboveOne_DefaultsToOneUnit()
    {
        ConsumeItemViewModel viewModel = new("Beans", 3.5);

        Assert.Equal("Beans", viewModel.ItemName);
        Assert.Equal(Format(3.5), viewModel.AvailableQuantityText);
        Assert.Equal($"Available: {Format(3.5)}", viewModel.AvailableText);
        Assert.Equal(1m, viewModel.Quantity);
        Assert.Null(viewModel.Result);
        Assert.False(viewModel.HasValidationMessage);
    }

    [Fact]
    public void Constructor_WithAFractionalRemainder_DefaultsToTheWholeRemainder()
    {
        ConsumeItemViewModel viewModel = new("Beans", 0.4);

        Assert.Equal(0.4m, viewModel.Quantity);
    }

    [Fact]
    public void Constructor_WithASmallRemainder_ShowsThePrecisionTheServiceUses()
    {
        // The service's delete epsilon is 1e-9, so a real remainder such as 0.0004
        // must not be displayed as zero.
        ConsumeItemViewModel viewModel = new("Beans", 0.0004);

        Assert.Equal(Format(0.0004), viewModel.AvailableQuantityText);
        Assert.NotEqual(Format(0), viewModel.AvailableQuantityText);
        Assert.Equal($"Available: {Format(0.0004)}", viewModel.AvailableText);
    }

    [Fact]
    public void Consume_WithAValidAmount_SetsTheResultAndCloses()
    {
        ConsumeItemViewModel viewModel = new("Beans", 3);
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.Quantity = 2.5m;

        viewModel.ConsumeCommand.Execute(null);

        Assert.Equal(2.5, viewModel.Result);
        Assert.True(closed);
        Assert.False(viewModel.HasValidationMessage);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Consume_WithANonPositiveAmount_ShowsValidationAndStaysOpen(int amount)
    {
        ConsumeItemViewModel viewModel = new("Beans", 3);
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.Quantity = amount;

        viewModel.ConsumeCommand.Execute(null);

        Assert.Null(viewModel.Result);
        Assert.False(closed);
        Assert.True(viewModel.HasValidationMessage);
        Assert.Contains("greater than zero", viewModel.ValidationMessage!);
    }

    [Fact]
    public void Consume_WithNoAmount_ShowsValidationAndStaysOpen()
    {
        ConsumeItemViewModel viewModel = new("Beans", 3);
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.Quantity = null;

        viewModel.ConsumeCommand.Execute(null);

        Assert.Null(viewModel.Result);
        Assert.False(closed);
        Assert.Contains("Enter a quantity", viewModel.ValidationMessage!);
    }

    [Fact]
    public void Consume_WithMoreThanAvailable_ShowsValidationAndStaysOpen()
    {
        ConsumeItemViewModel viewModel = new("Beans", 3);
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.Quantity = 3.5m;

        viewModel.ConsumeCommand.Execute(null);

        Assert.Null(viewModel.Result);
        Assert.False(closed);
        Assert.Contains($"at most {Format(3)}", viewModel.ValidationMessage!);
    }

    [Fact]
    public void Cancel_ClearsTheResultAndCloses()
    {
        ConsumeItemViewModel viewModel = new("Beans", 3);
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;

        viewModel.CancelCommand.Execute(null);

        Assert.Null(viewModel.Result);
        Assert.True(closed);
    }

    private static string Format(double value) =>
        value.ToString("0.#########", CultureInfo.CurrentCulture);
}
