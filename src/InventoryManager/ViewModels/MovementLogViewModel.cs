using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// Read-only movement log window: verify the hash chain, list entries newest
/// first, page back for older entries, and optionally filter to one node or to
/// moves into or out of one container's subtree. Nothing in this window writes to
/// the database.
/// </summary>
public sealed partial class MovementLogViewModel : ObservableObject
{
    private readonly IMovementLogService _log;
    private readonly string? _nodeLabel;
    private Guid? _nodeFilterId;
    private Guid? _subtreeContainerId;
    private CancellationTokenSource? _loadCancellation;
    private int _loadVersion;

    /// <summary>
    /// Creates the window and starts the first load. Exactly one of
    /// <paramref name="nodeId"/> and <paramref name="subtreeContainerId"/> is
    /// normally supplied: an item selected in the tree becomes the exact-node
    /// filter, and a container selected in the tree becomes "moves into or out of
    /// this container and its current subcontainers". Both null shows every entry.
    /// </summary>
    public MovementLogViewModel(
        IMovementLogService log,
        Guid? nodeId = null,
        string? nodeLabel = null,
        Guid? subtreeContainerId = null)
    {
        _log = log;
        _nodeLabel = nodeLabel;
        _nodeFilterId = nodeId;
        _subtreeContainerId = subtreeContainerId;
        HasFilter = nodeId is not null || subtreeContainerId is not null;
        FilterText = DescribeFilter();

        // Assign the backing field above, then start the first load explicitly so
        // the constructor never runs twice through a generated property setter.
        _ = ReloadAsync();
    }

    public ObservableCollection<MovementLogRowViewModel> Entries { get; } = [];

    /// <summary>The exact node whose moves are listed, when an item was selected.</summary>
    public Guid? ScopeNodeId => _nodeFilterId;

    /// <summary>
    /// The container whose moves are listed, when a container was selected. An
    /// entry matches when its source or its destination container is this
    /// container or one of its current descendants.
    /// </summary>
    public Guid? SubtreeContainerId => _subtreeContainerId;

    /// <summary>True when the list is scoped to moves into or out of a subtree.</summary>
    public bool IsSubtreeScope => _subtreeContainerId is not null;

    /// <summary>
    /// Empty-state text. The subtree wording states a result rather than a reason,
    /// so it is true both when the container exists and has no matching moves and
    /// when the scoped container has since been deleted (an empty subtree, which
    /// the reader reports as an empty page).
    /// </summary>
    public string EmptyMessage => IsSubtreeScope
        ? "No movements match this container scope."
        : HasFilter
            ? "No movements are recorded for this node."
            : "No movements have been logged yet.";

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);

    public bool IsEmpty => !IsBusy && !HasError && Entries.Count == 0;

    /// <summary>Busy while a page or a verification is loading, or both.</summary>
    public bool IsBusy => IsLoading;

    public bool HasVerification => !string.IsNullOrWhiteSpace(VerificationMessage);

    /// <summary>False only while a load is in flight and no result exists yet.</summary>
    public bool CanLoadMore => HasMore && !IsBusy;

    public event Action? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBusy))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    [NotifyCanExecuteChangedFor(nameof(RefreshCommand))]
    [NotifyCanExecuteChangedFor(nameof(ClearFilterCommand))]
    private bool _isLoading;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanLoadMore))]
    [NotifyCanExecuteChangedFor(nameof(LoadMoreCommand))]
    private bool _hasMore;

    /// <summary>The chain verification banner, or empty before the first result.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVerification))]
    private string _verificationMessage = string.Empty;

    /// <summary>
    /// True when verification found a broken or altered entry. False while a load
    /// is in flight or when the chain could not be verified at all, so a stale
    /// claim of integrity is never shown.
    /// </summary>
    [ObservableProperty]
    private bool _isChainBroken;

    /// <summary>True only when the whole chain verified on the current load.</summary>
    [ObservableProperty]
    private bool _isChainIntact;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(EmptyMessage))]
    [NotifyCanExecuteChangedFor(nameof(ClearFilterCommand))]
    private bool _hasFilter;

    [ObservableProperty]
    private string _filterText = "All nodes";

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    private string? _errorMessage;

    [RelayCommand(CanExecute = nameof(CanRefresh))]
    private async Task RefreshAsync() => await ReloadAsync();

    [RelayCommand(CanExecute = nameof(CanLoadMore))]
    private async Task LoadMoreAsync()
    {
        if (!CanLoadMore)
        {
            return;
        }

        CancellationTokenSource current = BeginLoad();
        int version = _loadVersion;

        IsLoading = true;
        ErrorMessage = null;
        StatusMessage = "Loading older entries…";

        try
        {
            MovementLogPage page = await _log.GetEntriesAsync(
                new MovementLogQuery(
                    NodeId: _nodeFilterId,
                    Offset: Entries.Count,
                    Limit: MovementLogLimits.DefaultPageSize,
                    SubtreeContainerId: _subtreeContainerId),
                current.Token);

            if (version == _loadVersion)
            {
                if (page.ScopeTooLarge)
                {
                    ApplyScopeTooLarge();
                }
                else
                {
                    AppendPage(page);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // A refresh, a filter change, or closing the window superseded it.
        }
        catch (Exception)
        {
            if (version == _loadVersion)
            {
                ErrorMessage = "Older entries could not be loaded. The database may have been closed or changed.";
                StatusMessage = "Load failed.";
            }
        }
        finally
        {
            EndLoad(current, version);
        }
    }

    [RelayCommand(CanExecute = nameof(CanClearFilter))]
    private async Task ClearFilterAsync()
    {
        _nodeFilterId = null;
        _subtreeContainerId = null;
        HasFilter = false;
        FilterText = DescribeFilter();
        OnPropertyChanged(nameof(ScopeNodeId));
        OnPropertyChanged(nameof(SubtreeContainerId));
        OnPropertyChanged(nameof(IsSubtreeScope));
        await ReloadAsync();
    }

    [RelayCommand]
    private void Close()
    {
        CancelPendingWork();
        CloseRequested?.Invoke();
    }

    /// <summary>
    /// Stops any in-flight load. Safe to call more than once, from the Close
    /// command, the window's Closing event, and dispose paths.
    /// </summary>
    public void CancelPendingWork()
    {
        CancellationTokenSource? load = _loadCancellation;
        _loadCancellation = null;
        Cancel(load);
    }

    private bool CanRefresh() => !IsBusy;

    private bool CanClearFilter() => HasFilter && !IsBusy;

    private async Task ReloadAsync()
    {
        CancellationTokenSource current = BeginLoad();
        int version = _loadVersion;

        Entries.Clear();
        IsLoading = true;
        HasMore = false;
        ErrorMessage = null;
        StatusMessage = "Verifying the movement log…";

        // Drop the previous result before the new one exists: a failed refresh
        // must not keep showing "Chain intact" from an earlier load.
        IsChainIntact = false;
        IsChainBroken = false;
        VerificationMessage = "Verifying the chain…";

        try
        {
            MovementLogPage page = await _log.GetEntriesAsync(
                new MovementLogQuery(
                    NodeId: _nodeFilterId,
                    Offset: 0,
                    Limit: MovementLogLimits.DefaultPageSize,
                    SubtreeContainerId: _subtreeContainerId),
                current.Token);
            MovementLogVerification verification = await _log.VerifyAsync(current.Token);

            if (version == _loadVersion)
            {
                ApplyVerification(verification);

                if (page.ScopeTooLarge)
                {
                    ApplyScopeTooLarge();
                }
                else
                {
                    AppendPage(page);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // The window closed or another load replaced this one.
        }
        catch (Exception)
        {
            if (version == _loadVersion)
            {
                ErrorMessage = "The movement log could not be read. The database may have been closed or changed.";
                StatusMessage = "Load failed.";
                VerificationMessage = "The chain was not verified.";
            }
        }
        finally
        {
            EndLoad(current, version);
        }
    }

    private void ApplyVerification(MovementLogVerification verification)
    {
        IsChainIntact = verification.IsIntact;
        IsChainBroken = !verification.IsIntact && verification.FirstInvalidSequence is not null;

        if (verification.IsIntact)
        {
            VerificationMessage =
                $"Chain intact: {verification.EntryCount.ToString("N0", CultureInfo.InvariantCulture)} " +
                (verification.EntryCount == 1 ? "entry verified." : "entries verified.");
            return;
        }

        VerificationMessage = verification.FirstInvalidSequence is long sequence
            ? $"Chain broken at sequence {sequence.ToString("N0", CultureInfo.InvariantCulture)}: " +
              $"{verification.Reason}."
            : $"The chain could not be verified: {verification.Reason}.";
    }

    private void AppendPage(MovementLogPage page)
    {
        foreach (MovementLogEntryView entry in page.Entries)
        {
            Entries.Add(MovementLogRowViewModel.From(entry, isAlternate: Entries.Count % 2 == 1));
        }

        HasMore = page.HasMore;

        int count = Entries.Count;
        StatusMessage = count == 1
            ? "1 entry."
            : $"{count.ToString("N0", CultureInfo.InvariantCulture)} entries.";
    }

    /// <summary>
    /// Reports a scope the service refused because the container's subtree is
    /// larger than its cap. The list is cleared so no stale or partial page is
    /// claimed, and <see cref="HasMore"/> is cleared so "Load more" cannot retry
    /// the same scope. The verification banner is left alone: it covers the whole
    /// chain, not the filtered list.
    /// </summary>
    private void ApplyScopeTooLarge()
    {
        Entries.Clear();
        HasMore = false;
        ErrorMessage = "This container has too many subcontainers to filter the movement log.";
        StatusMessage = "Filter not applied.";
    }

    private string DescribeFilter()
    {
        if (_subtreeContainerId is Guid subtreeId)
        {
            return string.IsNullOrWhiteSpace(_nodeLabel)
                ? $"Moves into or out of container {subtreeId:D} and its current subcontainers"
                : $"Moves into or out of {_nodeLabel} and its current subcontainers · {subtreeId:D}";
        }

        if (_nodeFilterId is Guid nodeId)
        {
            return string.IsNullOrWhiteSpace(_nodeLabel)
                ? $"Node {nodeId:D}"
                : $"{_nodeLabel} · {nodeId:D}";
        }

        return "All nodes";
    }

    /// <summary>
    /// Starts a load: cancels the previous one and returns the new source. Each
    /// load owns and disposes its own source and only the newest one may apply a
    /// result.
    /// </summary>
    private CancellationTokenSource BeginLoad()
    {
        CancellationTokenSource current = new();
        CancellationTokenSource? previous = _loadCancellation;
        _loadCancellation = current;
        Cancel(previous);
        _loadVersion++;
        return current;
    }

    private void EndLoad(CancellationTokenSource current, int version)
    {
        if (version == _loadVersion)
        {
            IsLoading = false;
        }

        if (ReferenceEquals(_loadCancellation, current))
        {
            _loadCancellation = null;
        }

        current.Dispose();
    }

    private static void Cancel(CancellationTokenSource? cancellation)
    {
        if (cancellation is null)
        {
            return;
        }

        try
        {
            cancellation.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The load that owned it already finished and disposed it.
        }
    }
}
