using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Services;

namespace InventoryManager.ViewModels;

/// <summary>
/// One node of the lazy tree. Children load when the node is expanded, and
/// refreshes merge in place so expansion state and child view models survive.
/// </summary>
public sealed partial class InventoryNodeViewModel : ObservableObject
{
    private readonly ITreeQueryService _tree;
    private readonly Action<Exception> _onError;
    private readonly CancellationToken _treeCancellationToken;
    private readonly IInventoryProfileCatalog? _profileCatalog;
    private Task? _loadTask;

    public InventoryNodeViewModel(
        ITreeQueryService tree,
        NodeSummary summary,
        Action<Exception> onError,
        CancellationToken treeCancellationToken = default,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _tree = tree;
        _onError = onError;
        _treeCancellationToken = treeCancellationToken;
        _profileCatalog = profileCatalog;

        Id = summary.Id;
        Kind = summary.Kind;
        _name = summary.Name;
        _typeName = summary.TypeName;
        _typeIconKey = summary.TypeIconKey;
        _childCount = summary.ChildCount;
        _parentContainerId = summary.ParentContainerId;
        _isSystem = summary.IsSystem;
        _quantity = summary.Quantity;
        _expiryDate = summary.ExpiryDate;
        _maintenanceDate = summary.MaintenanceDate;
        _itemKind = summary.ItemKind;

        UpdatePlaceholder();
    }

    public InventoryNodeViewModel(
        ITreeQueryService tree,
        NodeDetails details,
        Action<Exception> onError,
        CancellationToken treeCancellationToken = default,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _tree = tree;
        _onError = onError;
        _treeCancellationToken = treeCancellationToken;
        _profileCatalog = profileCatalog;

        Id = details.Id;
        Kind = details.Kind;
        _name = details.Name;
        _typeName = details.TypeName;
        _typeIconKey = details.TypeIconKey;
        _childCount = details.ChildCount;
        _parentContainerId = details.ParentContainerId;
        _isSystem = details.IsSystem;
        _quantity = details.Quantity;
        _expiryDate = details.ExpiryDate;
        _maintenanceDate = details.MaintenanceDate;
        _itemKind = details.ItemKind;

        UpdatePlaceholder();
    }

    private InventoryNodeViewModel(
        ITreeQueryService tree,
        Action<Exception> onError,
        CancellationToken treeCancellationToken,
        IInventoryProfileCatalog? profileCatalog)
    {
        _tree = tree;
        _onError = onError;
        _treeCancellationToken = treeCancellationToken;
        _profileCatalog = profileCatalog;

        Id = Guid.NewGuid();
        Kind = NodeKind.Item;
        _name = string.Empty;
        _typeName = string.Empty;
        _hasLoadedChildren = true;
        IsPlaceholder = true;
    }

    public Guid Id { get; }

    public NodeKind Kind { get; }

    public bool IsContainer => Kind == NodeKind.Container;

    public ObservableCollection<InventoryNodeViewModel> Children { get; } = [];

    /// <summary>
    /// True for the invisible item that makes a lazy container look expandable
    /// to the default TreeViewItem theme until its real children are loaded.
    /// </summary>
    public bool IsPlaceholder { get; }

    public bool IsVisible => !IsPlaceholder;

    public bool HasPlaceholder => Children.Any(child => child.IsPlaceholder);

    public bool CanDrag =>
        !IsPlaceholder &&
        (!IsContainer || ReservedContainers.IsOrdinary(Id));

    public bool CanAcceptDrop =>
        !IsPlaceholder &&
        IsContainer &&
        Id != ReservedContainers.RootId;

    /// <summary>
    /// The loaded parent view model, when this node is attached to the tree.
    /// Kept in sync with the Children collections so ancestor walks are O(depth).
    /// </summary>
    public InventoryNodeViewModel? ParentNode { get; internal set; }

    [ObservableProperty]
    private Guid? _parentContainerId;

    [ObservableProperty]
    private bool _isDropTarget;

    public string IconKey => NodeIconKey.Resolve(Kind, TypeName, Id, TypeIconKey, _profileCatalog);

    public bool ShowChildCount => IsContainer && ChildCount > 0;

    public string AccessibleName => IsContainer
        ? $"{Name}, {TypeName}, {ChildCount} children"
        : string.IsNullOrEmpty(DetailText)
            ? $"{Name}, {TypeName}"
            : $"{Name}, {TypeName}, {DetailText}";

    /// <summary>
    /// True for Note, List, and Attachment leaves. Their quantity and dates are
    /// not user data, so the tree never shows them.
    /// </summary>
    public bool IsContentItem => ItemKind is ItemKind kind && ItemKindRules.IsContent(kind);

    public string DetailText
    {
        get
        {
            if (IsContainer || IsContentItem)
            {
                return string.Empty;
            }

            List<string> parts = [];

            if (Quantity is double quantity)
            {
                parts.Add($"×{quantity.ToString("0.###", CultureInfo.CurrentCulture)}");
            }

            if (ExpiryDate is DateOnly expiry)
            {
                parts.Add($"exp {expiry.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
            }

            if (MaintenanceDate is DateOnly maintenance)
            {
                parts.Add($"maint {maintenance.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
            }

            return string.Join(" · ", parts);
        }
    }

    public bool HasDetail => !string.IsNullOrEmpty(DetailText);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private string _name;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(IconKey))]
    private string _typeName;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconKey))]
    private string? _typeIconKey;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChildCount))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private int _childCount;

    [ObservableProperty]
    private bool _isSystem;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private double? _quantity;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private DateOnly? _expiryDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    private DateOnly? _maintenanceDate;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(IsContentItem))]
    private ItemKind? _itemKind;

    [ObservableProperty]
    private bool _isExpanded;

    /// <summary>True only for a node that matched the active search, not its ancestors.</summary>
    [ObservableProperty]
    private bool _isSearchMatch;

    [ObservableProperty]
    private bool _hasLoadedChildren;

    [ObservableProperty]
    private bool _isLoadingChildren;

    partial void OnIsExpandedChanged(bool value)
    {
        if (!value || !IsContainer || HasLoadedChildren)
        {
            return;
        }

        _ = LoadChildrenSafeAsync();
    }

    partial void OnChildCountChanged(int value) => UpdatePlaceholder();

    partial void OnHasLoadedChildrenChanged(bool value) => UpdatePlaceholder();

    /// <summary>Loads children once; safe to call repeatedly or concurrently.</summary>
    public Task EnsureChildrenLoadedAsync(CancellationToken cancellationToken = default)
    {
        if (!IsContainer || HasLoadedChildren)
        {
            return Task.CompletedTask;
        }

        return LoadChildrenAsync(forceReload: false, cancellationToken);
    }

    public Task LoadChildrenAsync(bool forceReload = false, CancellationToken cancellationToken = default)
    {
        if (!IsContainer)
        {
            return Task.CompletedTask;
        }

        if (!forceReload && HasLoadedChildren)
        {
            return Task.CompletedTask;
        }

        if (_loadTask is { IsCompleted: false })
        {
            return _loadTask;
        }

        CancellationToken token = cancellationToken.CanBeCanceled
            ? cancellationToken
            : _treeCancellationToken;

        _loadTask = LoadChildrenCoreAsync(token);
        return _loadTask;
    }

    /// <summary>
    /// Re-reads only this node's summary. Used after a type change, where many
    /// labels can change but the tree structure has not.
    /// </summary>
    public async Task RefreshSummaryAsync(CancellationToken cancellationToken = default)
    {
        CancellationToken token = cancellationToken.CanBeCanceled
            ? cancellationToken
            : _treeCancellationToken;

        NodeDetails? details = await _tree.GetNodeAsync(Id, token);

        if (details is not null)
        {
            ApplyDetails(details);
        }
    }

    /// <summary>
    /// Re-reads this node's summary and, when it is expanded, its children.
    /// Existing child view models are reused, so their expansion state survives.
    /// </summary>
    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        CancellationToken token = cancellationToken.CanBeCanceled
            ? cancellationToken
            : _treeCancellationToken;

        NodeDetails? details = await _tree.GetNodeAsync(Id, token);
        if (details is null)
        {
            return;
        }

        ApplyDetails(details);

        // Reload a cached child list even while collapsed: a mutation may have
        // happened in another branch, and the next expansion must not show a
        // stale list. Nodes whose children were never loaded stay lazy.
        if (IsContainer && HasLoadedChildren)
        {
            await LoadChildrenAsync(forceReload: true, token);
        }
    }

    private async Task LoadChildrenCoreAsync(CancellationToken cancellationToken)
    {
        IsLoadingChildren = true;

        try
        {
            IReadOnlyList<NodeSummary> summaries = await _tree.GetChildrenAsync(Id, cancellationToken);
            ApplyChildren(summaries);
            HasLoadedChildren = true;
            ChildCount = Children.Count(child => !child.IsPlaceholder);
        }
        finally
        {
            IsLoadingChildren = false;
            _loadTask = null;
        }
    }

    private async Task LoadChildrenSafeAsync()
    {
        try
        {
            await LoadChildrenAsync(forceReload: false, _treeCancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The database was switched or closed; this branch is no longer live.
        }
        catch (Exception exception)
        {
            _onError(exception);
        }
    }

    private void ApplyChildren(IReadOnlyList<NodeSummary> summaries)
    {
        RemovePlaceholders();

        Dictionary<Guid, InventoryNodeViewModel> existing = Children.ToDictionary(child => child.Id);
        List<InventoryNodeViewModel> desired = [];

        foreach (NodeSummary summary in summaries)
        {
            if (existing.TryGetValue(summary.Id, out InventoryNodeViewModel? node))
            {
                node.ApplySummary(summary);
                desired.Add(node);
            }
            else
            {
                desired.Add(new InventoryNodeViewModel(
                    _tree,
                    summary,
                    _onError,
                    _treeCancellationToken,
                    _profileCatalog));
            }
        }

        for (int index = Children.Count - 1; index >= 0; index--)
        {
            if (!desired.Contains(Children[index]))
            {
                Children[index].ParentNode = null;
                Children.RemoveAt(index);
            }
        }

        foreach (InventoryNodeViewModel node in desired)
        {
            node.ParentNode = this;
        }

        for (int index = 0; index < desired.Count; index++)
        {
            if (index < Children.Count && ReferenceEquals(Children[index], desired[index]))
            {
                continue;
            }

            int currentIndex = Children.IndexOf(desired[index]);

            if (currentIndex >= 0)
            {
                Children.Move(currentIndex, index);
            }
            else
            {
                Children.Insert(index, desired[index]);
            }
        }
    }

    private void UpdatePlaceholder()
    {
        if (IsPlaceholder)
        {
            return;
        }

        bool shouldShow = IsContainer && ChildCount > 0 && !HasLoadedChildren;

        if (shouldShow && !HasPlaceholder)
        {
            InventoryNodeViewModel placeholder = new(_tree, _onError, _treeCancellationToken, _profileCatalog)
            {
                ParentNode = this,
            };
            Children.Add(placeholder);
        }
        else if (!shouldShow)
        {
            RemovePlaceholders();
        }
    }

    private void RemovePlaceholders()
    {
        for (int index = Children.Count - 1; index >= 0; index--)
        {
            if (Children[index].IsPlaceholder)
            {
                Children[index].ParentNode = null;
                Children.RemoveAt(index);
            }
        }
    }

    private void ApplySummary(NodeSummary summary)
    {
        Name = summary.Name;
        TypeName = summary.TypeName;
        TypeIconKey = summary.TypeIconKey;
        ChildCount = summary.ChildCount;
        ParentContainerId = summary.ParentContainerId;
        IsSystem = summary.IsSystem;
        Quantity = summary.Quantity;
        ExpiryDate = summary.ExpiryDate;
        MaintenanceDate = summary.MaintenanceDate;
        ItemKind = summary.ItemKind;
    }

    private void ApplyDetails(NodeDetails details)
    {
        Name = details.Name;
        TypeName = details.TypeName;
        TypeIconKey = details.TypeIconKey;
        IsSystem = details.IsSystem;
        ChildCount = details.ChildCount;
        ParentContainerId = details.ParentContainerId;
        Quantity = details.Quantity;
        ExpiryDate = details.ExpiryDate;
        MaintenanceDate = details.MaintenanceDate;
        ItemKind = details.ItemKind;
    }
}
