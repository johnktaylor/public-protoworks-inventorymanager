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
        IInventoryProfileCatalog? profileCatalog = null,
        CancellationToken cancellationToken = default)
    {
        _tree = tree;
        _onError = onError;
        _treeCancellationToken = cancellationToken;
        _profileCatalog = profileCatalog;

        Id = summary.Id;
        Kind = summary.Kind;
        Name = summary.Name;
        TypeName = summary.TypeName;
        TypeIconKey = summary.TypeIconKey;
        ChildCount = summary.ChildCount;
        TotalItemCount = summary.TotalItemCount;
        TotalItemQuantity = summary.TotalItemQuantity;
        ParentContainerId = summary.ParentContainerId;
        IsSystem = summary.IsSystem;
        Quantity = summary.Quantity;
        ExpiryDate = summary.ExpiryDate;
        MaintenanceDate = summary.MaintenanceDate;
        ItemKind = summary.ItemKind;
        VirtualGroupingMode = summary.VirtualGroupingMode;
        ItemSortField = summary.ItemSortField;
        ItemSortDirection = summary.ItemSortDirection;

        UpdatePlaceholder();
    }

    public InventoryNodeViewModel(
        ITreeQueryService tree,
        NodeDetails details,
        Action<Exception> onError,
        IInventoryProfileCatalog? profileCatalog = null,
        CancellationToken cancellationToken = default)
    {
        _tree = tree;
        _onError = onError;
        _treeCancellationToken = cancellationToken;
        _profileCatalog = profileCatalog;

        Id = details.Id;
        Kind = details.Kind;
        Name = details.Name;
        TypeName = details.TypeName;
        TypeIconKey = details.TypeIconKey;
        ChildCount = details.ChildCount;
        TotalItemCount = details.TotalItemCount;
        TotalItemQuantity = details.TotalItemQuantity;
        ParentContainerId = details.ParentContainerId;
        IsSystem = details.IsSystem;
        Quantity = details.Quantity;
        ExpiryDate = details.ExpiryDate;
        MaintenanceDate = details.MaintenanceDate;
        ItemKind = details.ItemKind;
        VirtualGroupingMode = details.VirtualGroupingMode;
        ItemSortField = details.ItemSortField;
        ItemSortDirection = details.ItemSortDirection;

        UpdatePlaceholder();
    }

    internal InventoryNodeViewModel(
        ITreeQueryService tree,
        VirtualItemGroup group,
        Action<Exception> onError,
        IInventoryProfileCatalog? profileCatalog = null,
        CancellationToken cancellationToken = default)
    {
        _tree = tree;
        _onError = onError;
        _treeCancellationToken = cancellationToken;
        _profileCatalog = profileCatalog;

        Id = Guid.NewGuid();
        Kind = NodeKind.Item;
        IsVirtualGroup = true;
        VirtualGroupKey = group.GroupKey;
        HasLoadedChildren = true;
        ParentContainerId = group.ContainerId;

        ApplyVirtualGroup(group);
    }

    private InventoryNodeViewModel(
        ITreeQueryService tree,
        Action<Exception> onError,
        IInventoryProfileCatalog? profileCatalog = null,
        CancellationToken cancellationToken = default)
    {
        _tree = tree;
        _onError = onError;
        _treeCancellationToken = cancellationToken;
        _profileCatalog = profileCatalog;

        Id = Guid.NewGuid();
        Kind = NodeKind.Item;
        IsPlaceholder = true;
        Name = string.Empty;
        TypeName = string.Empty;
        HasLoadedChildren = true;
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

    /// <summary>
    /// True for a transient virtual item group node inside a container.
    /// </summary>
    public bool IsVirtualGroup { get; }

    public string? VirtualGroupKey { get; }

    public VirtualItemGroup? VirtualGroup { get; private set; }

    public bool IsVisible => !IsPlaceholder;

    public bool HasPlaceholder => Children.Any(child => child.IsPlaceholder);

    public bool CanDrag =>
        !IsPlaceholder &&
        (IsVirtualGroup
            ? VirtualGroupKey is not null && ParentContainerId is not null
            : !IsContainer || ReservedContainers.IsOrdinary(Id));

    public bool CanAcceptDrop =>
        !IsPlaceholder &&
        !IsVirtualGroup &&
        IsContainer &&
        Id != ReservedContainers.RootId;

    /// <summary>
    /// The loaded parent view model, when this node is attached to the tree.
    /// Kept in sync with the Children collections so ancestor walks are O(depth).
    /// </summary>
    public InventoryNodeViewModel? ParentNode { get; internal set; }

    [ObservableProperty]
    public partial Guid? ParentContainerId { get; set; }

    [ObservableProperty]
    public partial bool IsDropTarget { get; set; }

    public string IconKey => NodeIconKey.Resolve(Kind, TypeName, Id, TypeIconKey, _profileCatalog);

    public bool HasCustomPluralIcon =>
        IsVirtualGroup &&
        !string.IsNullOrWhiteSpace(IconKey) &&
        (_profileCatalog ?? InventoryProfileCatalog.BuiltIn).TryGetIcon(IconKey, out ProfileIconDefinition? icon) &&
        !string.IsNullOrWhiteSpace(icon.PluralPathData);

    public bool ShowChildCount => IsContainer && ChildCount > 0;

    public bool ShowGroupBadge => IsVirtualGroup;

    public string GroupBadgeText => IsVirtualGroup ? $"{GroupMemberCount} items" : string.Empty;

    public string AccessibleName => IsVirtualGroup
        ? string.IsNullOrEmpty(DetailText)
            ? $"{Name}, virtual group of {GroupMemberCount} items, {TypeName}"
            : $"{Name}, virtual group of {GroupMemberCount} items, {TypeName}, {DetailText}"
        : IsContainer
            ? string.IsNullOrEmpty(DetailText)
                ? $"{Name}, {TypeName}, {ChildCount} children"
                : $"{Name}, {TypeName}, {ChildCount} children, {DetailText}"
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
            if (IsPlaceholder || IsContentItem)
            {
                return string.Empty;
            }

            if (IsContainer)
            {
                if (TotalItemCount <= 0)
                {
                    return string.Empty;
                }

                string itemLabel = TotalItemCount == 1 ? "1 item" : $"{TotalItemCount} items";
                return $"{itemLabel} · ×{TotalItemQuantity.ToString("0.###", CultureInfo.CurrentCulture)} total";
            }

            List<string> parts = [];

            if (Quantity is double quantity)
            {
                parts.Add(IsVirtualGroup
                    ? $"×{quantity.ToString("0.###", CultureInfo.CurrentCulture)} total"
                    : $"×{quantity.ToString("0.###", CultureInfo.CurrentCulture)}");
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
    public partial string Name { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(IconKey))]
    [NotifyPropertyChangedFor(nameof(HasCustomPluralIcon))]
    public partial string TypeName { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IconKey))]
    [NotifyPropertyChangedFor(nameof(HasCustomPluralIcon))]
    public partial string? TypeIconKey { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowChildCount))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int ChildCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int TotalItemCount { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial double TotalItemQuantity { get; set; }

    [ObservableProperty]
    public partial bool IsSystem { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial double? Quantity { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial DateOnly? ExpiryDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial DateOnly? MaintenanceDate { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(DetailText))]
    [NotifyPropertyChangedFor(nameof(HasDetail))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    [NotifyPropertyChangedFor(nameof(IsContentItem))]
    public partial ItemKind? ItemKind { get; set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    /// <summary>True only for a node that matched the active search, not its ancestors.</summary>
    [ObservableProperty]
    public partial bool IsSearchMatch { get; set; }

    [ObservableProperty]
    public partial bool HasLoadedChildren { get; set; }

    [ObservableProperty]
    public partial VirtualGroupingMode VirtualGroupingMode { get; set; }

    [ObservableProperty]
    public partial bool EffectiveVirtualGroupingEnabled { get; set; }

    [ObservableProperty]
    public partial ContainerItemSortField ItemSortField { get; set; }

    [ObservableProperty]
    public partial ContainerSortDirection ItemSortDirection { get; set; }

    public ItemSortField EffectiveItemSortField { get; private set; }

    public SortDirection EffectiveItemSortDirection { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GroupBadgeText))]
    [NotifyPropertyChangedFor(nameof(AccessibleName))]
    public partial int GroupMemberCount { get; set; }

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
        if (IsVirtualGroup || IsPlaceholder)
        {
            return;
        }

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
        if (IsVirtualGroup || IsPlaceholder)
        {
            return;
        }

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
        try
        {
            ContainerChildrenView view = await _tree.GetContainerChildrenViewAsync(Id, cancellationToken);
            VirtualGroupingMode = view.ContainerVirtualGroupingMode;
            EffectiveVirtualGroupingEnabled = view.EffectiveVirtualGroupingEnabled;
            ItemSortField = view.ContainerItemSortField;
            ItemSortDirection = view.ContainerItemSortDirection;
            EffectiveItemSortField = view.EffectiveItemSortField;
            EffectiveItemSortDirection = view.EffectiveItemSortDirection;
            ApplyChildrenView(view);
            HasLoadedChildren = true;
            ChildCount = view.Containers.Count + view.Items.Count;
            TotalItemCount = view.TotalItemCount;
            TotalItemQuantity = view.TotalItemQuantity;
        }
        finally
        {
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

    private void ApplyChildrenView(ContainerChildrenView view)
    {
        RemovePlaceholders();

        Dictionary<Guid, InventoryNodeViewModel> existingNodes = [];
        Dictionary<string, InventoryNodeViewModel> existingGroups = new(StringComparer.Ordinal);

        foreach (InventoryNodeViewModel child in Children)
        {
            if (child.IsVirtualGroup && child.VirtualGroupKey is not null)
            {
                existingGroups[child.VirtualGroupKey] = child;
            }
            else if (!child.IsPlaceholder)
            {
                existingNodes[child.Id] = child;
            }
        }

        List<InventoryNodeViewModel> desired = [];

        foreach (NodeSummary summary in view.Containers)
        {
            desired.Add(ReuseOrCreate(summary, existingNodes));
        }

        List<TreeItemEntry> itemEntries = new(view.UngroupedItems.Count + view.VirtualGroups.Count);
        foreach (NodeSummary item in view.UngroupedItems)
        {
            itemEntries.Add(new TreeItemEntry(SortableItemKey.FromItem(item), item, null));
        }

        foreach (VirtualItemGroup group in view.VirtualGroups)
        {
            itemEntries.Add(new TreeItemEntry(SortableItemKey.FromGroup(group), null, group));
        }

        itemEntries.Sort((left, right) => ContainerItemSorter.Compare(
            left.SortKey,
            right.SortKey,
            view.EffectiveItemSortField,
            view.EffectiveItemSortDirection));

        foreach (TreeItemEntry entry in itemEntries)
        {
            if (entry.Group is { } group)
            {
                if (existingGroups.TryGetValue(group.GroupKey, out InventoryNodeViewModel? existingGroup))
                {
                    existingGroup.ApplyVirtualGroup(group);
                    desired.Add(existingGroup);
                }
                else
                {
                    desired.Add(new InventoryNodeViewModel(
                        _tree,
                        group,
                        _onError,
                        _profileCatalog,
                        _treeCancellationToken));
                }
            }
            else if (entry.Item is { } item)
            {
                desired.Add(ReuseOrCreate(item, existingNodes));
            }
        }

        MergeChildren(desired);
    }

    private void ApplyVirtualGroup(VirtualItemGroup group)
    {
        VirtualGroup = group;
        Name = group.Name;
        TypeName = group.TypeName;
        TypeIconKey = group.TypeIconKey;
        ParentContainerId = group.ContainerId;
        Quantity = group.TotalQuantity;
        ExpiryDate = group.ExpiryDate;
        MaintenanceDate = group.MaintenanceDate;
        ItemKind = group.ItemKind;
        GroupMemberCount = group.Members.Count;

        Dictionary<Guid, InventoryNodeViewModel> existingMembers = Children
            .Where(child => !child.IsPlaceholder)
            .ToDictionary(child => child.Id);
        List<InventoryNodeViewModel> desiredMembers = new(group.Members.Count);

        foreach (NodeSummary member in group.Members)
        {
            desiredMembers.Add(ReuseOrCreate(member, existingMembers));
        }

        MergeChildren(desiredMembers);
    }

    private InventoryNodeViewModel ReuseOrCreate(
        NodeSummary summary,
        Dictionary<Guid, InventoryNodeViewModel> existing)
    {
        if (existing.TryGetValue(summary.Id, out InventoryNodeViewModel? node))
        {
            node.ApplySummary(summary);
            return node;
        }

        return new InventoryNodeViewModel(
            _tree,
            summary,
            _onError,
            _profileCatalog,
            _treeCancellationToken);
    }

    private void MergeChildren(List<InventoryNodeViewModel> desired)
    {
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

    private readonly record struct TreeItemEntry(
        SortableItemKey SortKey,
        NodeSummary? Item,
        VirtualItemGroup? Group);

    private void UpdatePlaceholder()
    {
        if (IsPlaceholder)
        {
            return;
        }

        bool shouldShow = IsContainer && ChildCount > 0 && !HasLoadedChildren;

        if (shouldShow && !HasPlaceholder)
        {
            InventoryNodeViewModel placeholder = new(_tree, _onError, _profileCatalog, _treeCancellationToken)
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
        TotalItemCount = summary.TotalItemCount;
        TotalItemQuantity = summary.TotalItemQuantity;
        ParentContainerId = summary.ParentContainerId;
        IsSystem = summary.IsSystem;
        Quantity = summary.Quantity;
        ExpiryDate = summary.ExpiryDate;
        MaintenanceDate = summary.MaintenanceDate;
        ItemKind = summary.ItemKind;
        VirtualGroupingMode = summary.VirtualGroupingMode;
        ItemSortField = summary.ItemSortField;
        ItemSortDirection = summary.ItemSortDirection;
    }

    private void ApplyDetails(NodeDetails details)
    {
        Name = details.Name;
        TypeName = details.TypeName;
        TypeIconKey = details.TypeIconKey;
        IsSystem = details.IsSystem;
        ChildCount = details.ChildCount;
        TotalItemCount = details.TotalItemCount;
        TotalItemQuantity = details.TotalItemQuantity;
        ParentContainerId = details.ParentContainerId;
        Quantity = details.Quantity;
        ExpiryDate = details.ExpiryDate;
        MaintenanceDate = details.MaintenanceDate;
        ItemKind = details.ItemKind;
        VirtualGroupingMode = details.VirtualGroupingMode;
        ItemSortField = details.ItemSortField;
        ItemSortDirection = details.ItemSortDirection;
    }
}
