using System.Globalization;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The read-only movement-log window state: first load, verification banner,
/// selected-node filter, "load more", and the error/retry path. Every test that
/// needs history uses a real temporary database.
/// </summary>
public sealed class MovementLogViewModelTests : DatabaseTest
{
    [Fact]
    public async Task Constructor_LoadsTheFirstPageAndShowsTheIntactBanner()
    {
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage(
                [View(2, "Rice"), View(1, "Beans")],
                HasMore: false),
            Verification = new MovementLogVerification(true, 2, null, null),
        };

        MovementLogViewModel viewModel = new(log);
        await WaitForLoadAsync(viewModel);

        Assert.Equal(["Rice", "Beans"], viewModel.Entries.Select(entry => entry.NodeName));
        Assert.Equal("2 entries.", viewModel.StatusMessage);
        Assert.True(viewModel.HasVerification);
        Assert.True(viewModel.IsChainIntact);
        Assert.False(viewModel.IsChainBroken);
        Assert.Equal("Chain intact: 2 entries verified.", viewModel.VerificationMessage);
        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.HasMore);
        Assert.Equal(1, log.VerifyCount);
    }

    [Fact]
    public void RowViewModel_PrintsTheLocalTimeWithItsOffset()
    {
        MovementLogEntryView entry = View(1, "Beans");

        MovementLogRowViewModel row = MovementLogRowViewModel.From(entry, isAlternate: false);

        // The expected text uses the same conversion as the view model, so the
        // assertion stays independent of the machine's time zone. The printed
        // offset is what makes a repeated wall-clock minute during a daylight
        // saving fold unambiguous; a fold-specific assertion would need a fixed
        // time zone, which the formatter does not take.
        Assert.Equal(
            entry.MovedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            row.WhenText);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2} [+-]\d{2}:\d{2}$", row.WhenText);
    }

    [Fact]
    public async Task Constructor_WithASelectedNode_AppliesTheFilterAndNamesIt()
    {
        Guid nodeId = Guid.NewGuid();
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage([], HasMore: false),
        };

        MovementLogViewModel viewModel = new(log, nodeId, "Beans");
        await WaitForLoadAsync(viewModel);

        MovementLogQuery query = Assert.Single(log.Queries);
        Assert.Equal(nodeId, query.NodeId);
        Assert.True(viewModel.HasFilter);
        Assert.Equal($"Beans · {nodeId:D}", viewModel.FilterText);
        Assert.Equal("No movements are recorded for this node.", viewModel.EmptyMessage);
        Assert.True(viewModel.IsEmpty);
    }

    [Fact]
    public async Task Constructor_WhenVerificationFindsABrokenEntry_ShowsTheFirstInvalidSequence()
    {
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage([View(2, "Rice")], HasMore: false),
            Verification = new MovementLogVerification(
                IsIntact: false,
                EntryCount: 1,
                FirstInvalidSequence: 2,
                Reason: "its stored hash does not match its content"),
        };

        MovementLogViewModel viewModel = new(log);
        await WaitForLoadAsync(viewModel);

        Assert.True(viewModel.IsChainBroken);
        Assert.False(viewModel.IsChainIntact);
        Assert.Equal(
            "Chain broken at sequence 2: its stored hash does not match its content.",
            viewModel.VerificationMessage);
    }

    [Fact]
    public async Task ClearFilter_ShowsEveryNodeAgain()
    {
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage([], HasMore: false),
        };

        MovementLogViewModel viewModel = new(log, Guid.NewGuid(), "Beans");
        await WaitForLoadAsync(viewModel);
        Assert.True(viewModel.ClearFilterCommand.CanExecute(null));

        await viewModel.ClearFilterCommand.ExecuteAsync(null);
        await WaitForLoadAsync(viewModel);

        Assert.False(viewModel.HasFilter);
        Assert.Equal("All nodes", viewModel.FilterText);
        Assert.Equal("No movements have been logged yet.", viewModel.EmptyMessage);
        Assert.Null(log.Queries[^1].NodeId);
        Assert.False(viewModel.ClearFilterCommand.CanExecute(null));
    }

    [Fact]
    public async Task LoadMore_AppendsTheNextPageAndStopsWhenNoOlderEntriesRemain()
    {
        FakeMovementLogService log = new()
        {
            PageFor = query => query.Offset == 0
                ? new MovementLogPage([View(4, "Rice"), View(3, "Oats")], HasMore: true)
                : new MovementLogPage([View(2, "Beans"), View(1, "Apples")], HasMore: false),
        };

        MovementLogViewModel viewModel = new(log);
        await WaitForLoadAsync(viewModel);
        Assert.True(viewModel.CanLoadMore);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        Assert.Equal(
            ["Rice", "Oats", "Beans", "Apples"],
            viewModel.Entries.Select(entry => entry.NodeName));
        Assert.Equal(["4", "3", "2", "1"], viewModel.Entries.Select(entry => entry.SequenceText));
        Assert.Equal(2, log.Queries[^1].Offset);
        Assert.Equal(MovementLogLimits.DefaultPageSize, log.Queries[^1].Limit);
        Assert.False(viewModel.HasMore);
        Assert.False(viewModel.CanLoadMore);
        Assert.Equal("4 entries.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task WhenTheFirstLoadFails_ShowsTheErrorAndARetryRecovers()
    {
        FakeMovementLogService log = new()
        {
            PageFor = _ => throw new InvalidOperationException("The database was closed."),
        };

        MovementLogViewModel viewModel = new(log);
        await WaitForLoadAsync(viewModel);

        Assert.True(viewModel.HasError);
        Assert.Equal("Load failed.", viewModel.StatusMessage);
        Assert.False(viewModel.IsBusy);
        Assert.False(viewModel.IsEmpty);
        Assert.Empty(viewModel.Entries);

        log.PageFor = _ => new MovementLogPage([View(1, "Beans")], HasMore: false);
        log.Verification = new MovementLogVerification(true, 1, null, null);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasError);
        Assert.Equal("Beans", Assert.Single(viewModel.Entries).NodeName);
        Assert.Equal("Chain intact: 1 entry verified.", viewModel.VerificationMessage);
    }

    [Fact]
    public async Task Refresh_WhenVerificationFails_DoesNotKeepTheIntactBanner()
    {
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage([View(1, "Beans")], HasMore: false),
            Verification = new MovementLogVerification(true, 1, null, null),
        };

        MovementLogViewModel viewModel = new(log);
        await WaitForLoadAsync(viewModel);
        Assert.True(viewModel.IsChainIntact);

        log.VerifyFailure = new InvalidOperationException("The database was closed.");
        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.True(viewModel.HasError);
        Assert.True(viewModel.HasVerification);
        Assert.False(viewModel.IsChainIntact);
        Assert.False(viewModel.IsChainBroken);
        Assert.Equal("The chain was not verified.", viewModel.VerificationMessage);
    }

    [Fact]
    public async Task Refresh_ClearsThePreviousVerificationResultWhileItIsRunning()
    {
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage([View(1, "Beans")], HasMore: false),
            Verification = new MovementLogVerification(true, 1, null, null),
        };

        MovementLogViewModel viewModel = new(log);
        await WaitForLoadAsync(viewModel);
        Assert.True(viewModel.IsChainIntact);

        log.Gate = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        Task refresh = viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.True(viewModel.IsLoading);
        Assert.True(viewModel.HasVerification);
        Assert.False(viewModel.IsChainIntact);
        Assert.False(viewModel.IsChainBroken);
        Assert.Equal("Verifying the chain…", viewModel.VerificationMessage);

        log.Gate.TrySetResult(true);
        await refresh;

        Assert.True(viewModel.IsChainIntact);
        Assert.Equal("Chain intact: 1 entry verified.", viewModel.VerificationMessage);
    }

    [Fact]
    public async Task WhenTheChainCannotBeVerified_ShowsTheCouldNotBeVerifiedBanner_NotBroken()
    {
        const string reason =
            "the log has more than 200,000 entries, which is more than this window can verify";

        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage([View(1, "Beans")], HasMore: false),
            Verification = new MovementLogVerification(
                IsIntact: false,
                EntryCount: MovementLogLimits.MaxVerifiedEntries,
                FirstInvalidSequence: null,
                Reason: reason),
        };

        MovementLogViewModel viewModel = new(log);
        await WaitForLoadAsync(viewModel);

        Assert.True(viewModel.HasVerification);
        Assert.False(viewModel.IsChainIntact);
        Assert.False(viewModel.IsChainBroken);
        Assert.Equal($"The chain could not be verified: {reason}.", viewModel.VerificationMessage);
    }

    [Fact]
    public async Task Constructor_WithASubtreeScope_QueriesItAndShowsTheSubtreeText()
    {
        Guid subtreeId = Guid.NewGuid();
        FakeMovementLogService labelled = new()
        {
            PageFor = _ => new MovementLogPage([], HasMore: false),
        };

        MovementLogViewModel viewModel = new(labelled, nodeLabel: "Kitchen", subtreeContainerId: subtreeId);
        await WaitForLoadAsync(viewModel);

        MovementLogQuery query = Assert.Single(labelled.Queries);
        Assert.Null(query.NodeId);
        Assert.Equal(subtreeId, query.SubtreeContainerId);
        Assert.True(viewModel.HasFilter);
        Assert.True(viewModel.IsSubtreeScope);
        Assert.Equal(subtreeId, viewModel.SubtreeContainerId);
        Assert.Null(viewModel.ScopeNodeId);
        Assert.Equal(
            $"Moves into or out of Kitchen and its current subcontainers · {subtreeId:D}",
            viewModel.FilterText);
        Assert.Equal("No movements match this container scope.", viewModel.EmptyMessage);

        FakeMovementLogService unlabelled = new()
        {
            PageFor = _ => new MovementLogPage([], HasMore: false),
        };

        MovementLogViewModel withoutLabel = new(unlabelled, subtreeContainerId: subtreeId);
        await WaitForLoadAsync(withoutLabel);

        Assert.Equal(
            $"Moves into or out of container {subtreeId:D} and its current subcontainers",
            withoutLabel.FilterText);
    }

    [Fact]
    public async Task LoadMore_WithASubtreeScope_SendsTheSameScopeOnTheNextPage()
    {
        Guid subtreeId = Guid.NewGuid();
        FakeMovementLogService log = new()
        {
            PageFor = query => query.Offset == 0
                ? new MovementLogPage([View(2, "Rice")], HasMore: true)
                : new MovementLogPage([View(1, "Beans")], HasMore: false),
        };

        MovementLogViewModel viewModel = new(log, subtreeContainerId: subtreeId);
        await WaitForLoadAsync(viewModel);

        await viewModel.LoadMoreCommand.ExecuteAsync(null);

        MovementLogQuery next = log.Queries[^1];
        Assert.Null(next.NodeId);
        Assert.Equal(subtreeId, next.SubtreeContainerId);
        Assert.Equal(1, next.Offset);
        Assert.Equal(2, viewModel.Entries.Count);
    }

    [Fact]
    public async Task ClearFilter_ClearsTheNodeAndSubtreeScopes()
    {
        Guid nodeId = Guid.NewGuid();
        Guid subtreeId = Guid.NewGuid();
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage([], HasMore: false),
        };

        MovementLogViewModel viewModel = new(log, nodeId, "Beans", subtreeId);
        await WaitForLoadAsync(viewModel);
        Assert.True(viewModel.IsSubtreeScope);
        Assert.Equal(subtreeId, viewModel.SubtreeContainerId);
        Assert.Equal(nodeId, viewModel.ScopeNodeId);

        await viewModel.ClearFilterCommand.ExecuteAsync(null);
        await WaitForLoadAsync(viewModel);

        Assert.False(viewModel.HasFilter);
        Assert.False(viewModel.IsSubtreeScope);
        Assert.Null(viewModel.SubtreeContainerId);
        Assert.Null(viewModel.ScopeNodeId);
        Assert.Equal("All nodes", viewModel.FilterText);
        Assert.Null(log.Queries[^1].NodeId);
        Assert.Null(log.Queries[^1].SubtreeContainerId);
    }

    [Fact]
    public async Task WhenTheSubtreeScopeIsTooLarge_ShowsTheFilterErrorAndNoRows()
    {
        Guid subtreeId = Guid.NewGuid();
        FakeMovementLogService log = new()
        {
            PageFor = _ => new MovementLogPage(
                [View(1, "Beans")],
                HasMore: true,
                ScopeTooLarge: true),
        };

        MovementLogViewModel viewModel = new(log, nodeLabel: "Kitchen", subtreeContainerId: subtreeId);
        await WaitForLoadAsync(viewModel);

        Assert.Empty(viewModel.Entries);
        Assert.False(viewModel.HasMore);
        Assert.False(viewModel.CanLoadMore);
        Assert.True(viewModel.HasError);
        Assert.False(viewModel.IsEmpty);
        Assert.Equal(
            "This container has too many subcontainers to filter the movement log.",
            viewModel.ErrorMessage);
        Assert.Equal("Filter not applied.", viewModel.StatusMessage);
        Assert.DoesNotContain("entries", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);

        // The verification banner covers the whole chain, not the filtered list.
        Assert.True(viewModel.HasVerification);
    }

    [Fact]
    public async Task WhenASubtreeLoadFails_ShowsTheErrorAndKeepsTheScopeForRetry()
    {
        Guid subtreeId = Guid.NewGuid();
        FakeMovementLogService log = new()
        {
            PageFor = _ => throw new InvalidOperationException("The database was closed."),
        };

        MovementLogViewModel viewModel = new(log, nodeLabel: "Kitchen", subtreeContainerId: subtreeId);
        await WaitForLoadAsync(viewModel);

        Assert.True(viewModel.HasError);
        Assert.Equal("Load failed.", viewModel.StatusMessage);
        Assert.Empty(viewModel.Entries);
        Assert.Equal(subtreeId, Assert.Single(log.Queries).SubtreeContainerId);

        log.PageFor = _ => new MovementLogPage([View(1, "Beans")], HasMore: false);
        log.Verification = new MovementLogVerification(true, 1, null, null);

        await viewModel.RefreshCommand.ExecuteAsync(null);

        Assert.False(viewModel.HasError);
        Assert.Equal("Beans", Assert.Single(viewModel.Entries).NodeName);
        Assert.Equal(subtreeId, log.Queries[^1].SubtreeContainerId);
    }

    [Fact]
    public async Task OpeningWithASelectedNode_FiltersTheRealLogAndShowsItsBanner()
    {
        Guid box = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid beans = await Db.AddItemAsync("Beans", box);
        Guid rice = await Db.AddItemAsync("Rice", box);
        await Db.Inventory.MoveItemAsync(beans, ReservedContainers.MainId);
        await Db.Inventory.MoveItemAsync(rice, ReservedContainers.MainId);

        MovementLogViewModel viewModel = new(Db.MovementLog, beans, "Beans");
        await WaitForLoadAsync(viewModel);

        MovementLogRowViewModel entry = Assert.Single(viewModel.Entries);
        Assert.Equal(beans.ToString("D"), entry.NodeId);
        Assert.Equal("Beans", entry.NodeName);
        Assert.Equal("Box", entry.FromContainerName);
        Assert.Equal("Storage", entry.ToContainerName);
        Assert.Equal("Chain intact: 2 entries verified.", viewModel.VerificationMessage);
        Assert.True(viewModel.IsChainIntact);
    }

    private static Task WaitForLoadAsync(MovementLogViewModel viewModel) =>
        TestApp.WaitForPropertyAsync(
            viewModel,
            nameof(MovementLogViewModel.IsLoading),
            () => !viewModel.IsLoading && (viewModel.HasVerification || viewModel.HasError));

    private static MovementLogEntryView View(long sequence, string name) =>
        new(
            sequence,
            new DateTimeOffset(2026, 10, 29, 12, 0, 0, TimeSpan.Zero).AddMinutes(sequence),
            NodeKind.Item,
            Guid.NewGuid(),
            name,
            ReservedContainers.MainId,
            "Home",
            ReservedContainers.UnallocatedId,
            "Unallocated",
            new string('a', MovementLogChain.HashLength),
            new string('b', MovementLogChain.HashLength));

    private sealed class FakeMovementLogService : IMovementLogService
    {
        public Func<MovementLogQuery, MovementLogPage> PageFor { get; set; } =
            _ => new MovementLogPage([], HasMore: false);

        public MovementLogVerification Verification { get; set; } =
            new(true, 0, null, null);

        /// <summary>Fails verification, as a closed database would.</summary>
        public Exception? VerifyFailure { get; set; }

        /// <summary>When set, a page request waits here until the test releases it.</summary>
        public TaskCompletionSource<bool>? Gate { get; set; }

        public List<MovementLogQuery> Queries { get; } = [];

        public int VerifyCount { get; private set; }

        public async Task<MovementLogPage> GetEntriesAsync(
            MovementLogQuery query,
            CancellationToken cancellationToken = default)
        {
            Queries.Add(query);

            if (Gate is { } gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            return PageFor(query);
        }

        public Task<MovementLogVerification> VerifyAsync(
            CancellationToken cancellationToken = default)
        {
            VerifyCount++;

            if (VerifyFailure is not null)
            {
                return Task.FromException<MovementLogVerification>(VerifyFailure);
            }

            return Task.FromResult(Verification);
        }
    }
}
