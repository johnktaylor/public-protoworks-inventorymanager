using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// JSON Lines export options prompt: validation of destination path, safe
/// attachment-exclusion default, confirmation, cancellation, and closing
/// without invoking a command. No Avalonia control is instantiated.
/// </summary>
public sealed class ExportOptionsViewModelTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void Constructor_WithMissingOrWhitespaceDestinationPath_ThrowsArgumentException(
        string? destinationPath)
    {
        Assert.ThrowsAny<ArgumentException>(() => new ExportOptionsViewModel(destinationPath!));
    }

    [Fact]
    public void Constructor_DefaultsToExcludingAttachmentsWithNullResult()
    {
        const string destinationPath = @"C:\exports\inventory.jsonl";

        ExportOptionsViewModel viewModel = new(destinationPath);

        Assert.Equal(destinationPath, viewModel.DestinationPath);
        Assert.False(viewModel.IncludeAttachments);
        Assert.Null(viewModel.Result);
    }

    [Fact]
    public void ExportCommand_WithDefaultIncludeAttachments_SetsResultFalseAndRequestsClose()
    {
        ExportOptionsViewModel viewModel = new(@"C:\exports\inventory.jsonl");
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;

        viewModel.ExportCommand.Execute(null);

        Assert.Equal(false, viewModel.Result);
        Assert.True(closed);
    }

    [Fact]
    public void ExportCommand_WithIncludeAttachmentsEnabled_SetsResultTrueAndRequestsClose()
    {
        ExportOptionsViewModel viewModel = new(@"C:\exports\inventory.jsonl");
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.IncludeAttachments = true;

        viewModel.ExportCommand.Execute(null);

        Assert.Equal(true, viewModel.Result);
        Assert.True(closed);
    }

    [Fact]
    public void CancelCommand_EvenAfterEnablingIncludeAttachments_SetsResultNullAndRequestsClose()
    {
        ExportOptionsViewModel viewModel = new(@"C:\exports\inventory.jsonl");
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.IncludeAttachments = true;

        viewModel.CancelCommand.Execute(null);

        Assert.Null(viewModel.Result);
        Assert.True(closed);
    }

    [Fact]
    public void UntouchedState_WithoutInvokingCommands_LeavesResultNull()
    {
        ExportOptionsViewModel viewModel = new(@"C:\exports\inventory.jsonl");
        bool closed = false;
        viewModel.CloseRequested += () => closed = true;
        viewModel.IncludeAttachments = true;

        Assert.Null(viewModel.Result);
        Assert.False(closed);
    }
}
