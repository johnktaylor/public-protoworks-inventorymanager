using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Window-level coverage for the movement log: the real compiled bindings render
/// the header and row grids with the same column origins, the empty state
/// appears, and the banner distinguishes intact, broken, and unverified states.
/// </summary>
[Collection("Headless UI tests")]
public sealed class MovementLogWindowHeadlessTests
{
    private static readonly MovementLogEntryView Entry = new(
        1,
        new DateTimeOffset(2026, 10, 29, 12, 0, 0, TimeSpan.Zero),
        NodeKind.Item,
        Guid.Parse("11111111-1111-4111-8111-111111111111"),
        "Beans",
        ReservedContainers.MainId,
        "Home",
        ReservedContainers.UnallocatedId,
        "Unallocated",
        new string('a', MovementLogChain.HashLength),
        new string('b', MovementLogChain.HashLength));

    [AvaloniaFact]
    public void MovementLogWindow_AlignsEachRowCellUnderItsHeader_AndRendersTheValues()
    {
        MovementLogViewModel viewModel = CreateViewModel(new MovementLogPage([Entry], HasMore: false));
        Assert.True(viewModel.HasVerification);

        MovementLogWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            Border header = window.GetVisualDescendants()
                .OfType<Border>()
                .Single(border => border.Classes.Contains("log-header"));
            Border row = window.GetVisualDescendants()
                .OfType<Border>()
                .Single(border => border.Classes.Contains("log-row"));

            List<TextBlock> headerCells = Cells(header);
            List<TextBlock> rowCells = Cells(row);

            Assert.Equal(
                ["#", "When", "Kind", "Node", "Node ID", "From container", "To container", "Hash"],
                headerCells.Select(cell => cell.Text));
            Assert.Equal(headerCells.Count, rowCells.Count);

            MovementLogRowViewModel expected = Assert.Single(viewModel.Entries);
            Assert.Equal(
                [
                    expected.SequenceText,
                    expected.WhenText,
                    expected.KindText,
                    expected.NodeName,
                    expected.NodeId,
                    expected.FromContainerName,
                    expected.ToContainerName,
                    expected.ShortHash,
                ],
                rowCells.Select(cell => cell.Text));

            for (int index = 0; index < headerCells.Count; index++)
            {
                Point? headerOrigin = headerCells[index].TranslatePoint(default, window);
                Point? rowOrigin = rowCells[index].TranslatePoint(default, window);

                Assert.NotNull(headerOrigin);
                Assert.NotNull(rowOrigin);
                Assert.Equal(headerOrigin.Value.X, rowOrigin.Value.X, precision: 1);
            }
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public void MovementLogWindow_WithNoEntries_ShowsTheEmptyMessage()
    {
        MovementLogViewModel viewModel = CreateViewModel(new MovementLogPage([], HasMore: false));
        MovementLogWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            Assert.True(viewModel.IsEmpty);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == viewModel.EmptyMessage && text.IsEffectivelyVisible);
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public void MovementLogWindow_Banner_ShowsIntactBrokenAndCannotVerifyStates()
    {
        MovementLogViewModel intact = CreateViewModel(
            new MovementLogPage([Entry], HasMore: false),
            new MovementLogVerification(true, 1, null, null));
        AssertBanner(windowModel: intact, expectedClass: "intact", forbiddenClass: "broken");

        MovementLogViewModel broken = CreateViewModel(
            new MovementLogPage([Entry], HasMore: false),
            new MovementLogVerification(false, 1, 1, "its stored hash does not match its content"));
        AssertBanner(windowModel: broken, expectedClass: "broken", forbiddenClass: "intact");

        MovementLogViewModel unverified = CreateViewModel(
            new MovementLogPage([Entry], HasMore: false),
            new MovementLogVerification(
                false,
                MovementLogLimits.MaxVerifiedEntries,
                null,
                "the log has more than 200000 entries, which is more than this window can verify"));
        AssertBanner(windowModel: unverified, expectedClass: null, forbiddenClass: "broken");

        Assert.Contains("could not be verified", unverified.VerificationMessage);
    }

    /// <summary>Shows the window for one state and checks the banner classes and text.</summary>
    private static void AssertBanner(
        MovementLogViewModel windowModel,
        string? expectedClass,
        string forbiddenClass)
    {
        MovementLogWindow window = new() { DataContext = windowModel };

        try
        {
            Show(window);

            Border banner = window.GetVisualDescendants()
                .OfType<Border>()
                .Single(border => border.Classes.Contains("banner"));

            Assert.True(banner.IsEffectivelyVisible);

            if (expectedClass is not null)
            {
                Assert.True(
                    banner.Classes.Contains(expectedClass),
                    $"Expected banner class '{expectedClass}'.");
            }

            Assert.False(
                banner.Classes.Contains(forbiddenClass),
                $"Banner must not carry class '{forbiddenClass}'.");

            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == windowModel.VerificationMessage && text.IsEffectivelyVisible);
        }
        finally
        {
            Close(window);
        }
    }

    [AvaloniaFact]
    public void MovementLogWindow_WithASubtreeScope_RendersTheScopeLineAndEmptyMessage()
    {
        Guid subtreeId = Guid.Parse("22222222-2222-4222-8222-222222222222");
        MovementLogViewModel viewModel = CreateViewModel(
            new MovementLogPage([], HasMore: false),
            subtreeContainerId: subtreeId,
            label: "Kitchen");
        MovementLogWindow window = new() { DataContext = viewModel };

        try
        {
            Show(window);

            TextBlock scope = window.GetVisualDescendants()
                .OfType<TextBlock>()
                .Single(text => AutomationProperties.GetName(text) == "Movement log scope");
            Assert.Equal(
                $"Moves into or out of Kitchen and its current subcontainers · {subtreeId:D}",
                scope.Text);
            Assert.True(scope.IsEffectivelyVisible);

            Assert.True(viewModel.IsEmpty);
            Assert.Contains(
                window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text == viewModel.EmptyMessage && text.IsEffectivelyVisible);
            Assert.Equal("No movements match this container scope.", viewModel.EmptyMessage);
        }
        finally
        {
            Close(window);
        }
    }

    private static MovementLogViewModel CreateViewModel(
        MovementLogPage page,
        MovementLogVerification? verification = null,
        Guid? subtreeContainerId = null,
        string? label = null) =>
        new(
            new StubMovementLogService(
                page,
                verification ?? new MovementLogVerification(true, page.Entries.Count, null, null)),
            nodeLabel: label,
            subtreeContainerId: subtreeContainerId);

    /// <summary>The header or row grid's text cells, left to right.</summary>
    private static List<TextBlock> Cells(Border border)
    {
        Grid grid = Assert.IsType<Grid>(border.Child);

        return grid.Children
            .OfType<TextBlock>()
            .OrderBy(Grid.GetColumn)
            .ToList();
    }

    private static void Show(Window window)
    {
        window.Show();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static void Close(Window window)
    {
        if (window.IsVisible)
        {
            window.Close();
            Dispatcher.UIThread.RunJobs();
        }
    }

    private sealed class StubMovementLogService(
        MovementLogPage page,
        MovementLogVerification verification) : IMovementLogService
    {
        public Task<MovementLogPage> GetEntriesAsync(
            MovementLogQuery query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(page);

        public Task<MovementLogVerification> VerifyAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(verification);
    }
}
