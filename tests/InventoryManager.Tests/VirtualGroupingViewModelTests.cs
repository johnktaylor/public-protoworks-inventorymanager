using System.Globalization;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using InventoryManager.Views.Dialogs;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// View-model tests for virtual item grouping: global and per-container
/// grouping commands, <see cref="ContainerEditorViewModel"/> persistence,
/// virtual group details &amp; member navigation, mutation reveal/dissolution,
/// and drag/drop rejection.
/// </summary>
public sealed class VirtualGroupingViewModelTests : ViewModelTest
{
    [Fact]
    public async Task ToggleGlobalVirtualGroupingCommand_UpdatesDatabasePreservesExpansionAndShowsGroupSummary()
    {
        Guid boxId = await Db.AddContainerAsync("Pantry Box", ReservedContainers.MainId);
        Guid beans1 = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 2,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Clock.Advance(TimeSpan.FromMinutes(1));
        Guid beans2 = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 3,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await App.InitializeAsync();
        Assert.False(App.ViewModel.GlobalVirtualGroupingEnabled);
        Assert.Equal("Inherit global (Off)", App.ViewModel.InheritGlobalGroupingMenuLabel);

        InventoryNodeViewModel mainNode = App.FindNode(ReservedContainers.MainId)!;
        await TestApp.ExpandAsync(mainNode);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);

        Assert.Equal(2, boxNode.ChildCount);
        Assert.Equal(2, boxNode.Children.Count);
        Assert.DoesNotContain(boxNode.Children, child => child.IsVirtualGroup);

        await App.ViewModel.ToggleGlobalVirtualGroupingCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.GlobalVirtualGroupingEnabled);
        Assert.True(await Db.VirtualGrouping.GetGlobalEnabledAsync());
        Assert.Equal("Inherit global (On)", App.ViewModel.InheritGlobalGroupingMenuLabel);
        Assert.Same(boxNode, App.FindNode(boxId));
        Assert.True(boxNode.IsExpanded);
        Assert.Equal(2, boxNode.ChildCount);

        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children);
        Assert.True(groupNode.IsVirtualGroup);
        Assert.Equal("Beans", groupNode.Name);
        Assert.Equal("2 items", groupNode.GroupBadgeText);
        Assert.Equal($"×{5.ToString("0.###", CultureInfo.CurrentCulture)} total", groupNode.DetailText);
        Assert.Equal([beans1, beans2], groupNode.Children.Select(child => child.Id).ToArray());

        // Toggle back off: group dissolves back into two direct children.
        await App.ViewModel.ToggleGlobalVirtualGroupingCommand.ExecuteAsync(null);

        Assert.False(App.ViewModel.GlobalVirtualGroupingEnabled);
        Assert.False(await Db.VirtualGrouping.GetGlobalEnabledAsync());
        Assert.True(boxNode.IsExpanded);
        Assert.Equal(2, boxNode.ChildCount);
        Assert.Equal(2, boxNode.Children.Count);
        Assert.All(boxNode.Children, child => Assert.False(child.IsVirtualGroup));
    }

    [Fact]
    public async Task PerContainerGroupingCommands_UpdateOverrideAndRefreshContainerChildren()
    {
        Guid boxId = await Db.AddContainerAsync("Bolt Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Bolt", boxId, quantity: 4);
        await Db.AddItemAsync("Bolt", boxId, quantity: 6);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);

        // Root cannot configure container virtual grouping.
        await App.SelectAsync(ReservedContainers.RootId, ReservedContainers.RootName);
        Assert.False(App.ViewModel.CanConfigureContainerVirtualGrouping);
        Assert.False(App.ViewModel.SetSelectedContainerGroupingEnabledCommand.CanExecute(null));

        await App.SelectAsync(boxId, "Bolt Box");
        Assert.True(App.ViewModel.CanConfigureContainerVirtualGrouping);
        Assert.True(App.ViewModel.IsSelectedContainerGroupingInherit);
        Assert.Equal("Virtual grouping: Inherit (Off)", App.ViewModel.SelectedContainerGroupingSummaryText);

        // Enable override on container while global is off.
        await App.ViewModel.SetSelectedContainerGroupingEnabledCommand.ExecuteAsync(null);

        Assert.Equal(VirtualGroupingMode.Enabled, App.ViewModel.SelectedContainerGroupingMode);
        Assert.True(App.ViewModel.IsSelectedContainerGroupingEnabled);
        Assert.Equal("Virtual grouping: Always group", App.ViewModel.SelectedContainerGroupingSummaryText);
        Assert.Equal(VirtualGroupingMode.Enabled, (await Db.GetNodeAsync(boxId)).VirtualGroupingMode);
        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children);
        Assert.True(groupNode.IsVirtualGroup);

        // Turn global on, then set container to Disabled -> ungroups despite global.
        await App.ViewModel.ToggleGlobalVirtualGroupingCommand.ExecuteAsync(null);
        await App.ViewModel.SetSelectedContainerGroupingDisabledCommand.ExecuteAsync(null);

        Assert.Equal(VirtualGroupingMode.Disabled, App.ViewModel.SelectedContainerGroupingMode);
        Assert.True(App.ViewModel.IsSelectedContainerGroupingDisabled);
        Assert.Equal("Virtual grouping: Never group", App.ViewModel.SelectedContainerGroupingSummaryText);
        Assert.Equal(VirtualGroupingMode.Disabled, (await Db.GetNodeAsync(boxId)).VirtualGroupingMode);
        Assert.Equal(2, boxNode.Children.Count);
        Assert.All(boxNode.Children, child => Assert.False(child.IsVirtualGroup));

        // Return to Inherit -> follows global (true) and regroups.
        await App.ViewModel.SetSelectedContainerGroupingInheritCommand.ExecuteAsync(null);

        Assert.Equal(VirtualGroupingMode.Inherit, App.ViewModel.SelectedContainerGroupingMode);
        Assert.True(App.ViewModel.IsSelectedContainerGroupingInherit);
        Assert.Equal("Virtual grouping: Inherit (On)", App.ViewModel.SelectedContainerGroupingSummaryText);
        Assert.Equal(VirtualGroupingMode.Inherit, (await Db.GetNodeAsync(boxId)).VirtualGroupingMode);
        Assert.True(Assert.Single(boxNode.Children).IsVirtualGroup);
    }

    [Fact]
    public async Task ContainerEditorViewModel_CreatesAndEditsContainerWithVirtualGroupingMode()
    {
        IReadOnlyList<ContainerTypeDetails> types = await Db.Types.GetContainerTypesAsync();
        IReadOnlyList<ParentOption> parents = ParentOptionFactory.Build(await Db.Tree.GetContainerChoicesAsync());

        ContainerEditorViewModel createEditor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            types,
            parents,
            existing: null,
            ReservedContainers.MainId,
            lockParent: false,
            globalVirtualGroupingEnabled: false)
        {
            Name = "Grouped Box",
        };
        createEditor.SelectedContainerType = types.Single(type => type.Name == "Box");
        createEditor.FieldRows.Single(row => row.Name == "Label").TextValue = "G-1";
        Assert.Equal("Inherit global (Off)", createEditor.VirtualGroupingChoices[0].Label);
        createEditor.SelectedVirtualGroupingChoice = createEditor.VirtualGroupingChoices
            .Single(choice => choice.Mode == VirtualGroupingMode.Enabled);

        await createEditor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(createEditor.Result);
        Guid createdId = createEditor.Result!.NodeId;
        NodeDetails created = await Db.GetNodeAsync(createdId);
        Assert.Equal(VirtualGroupingMode.Enabled, created.VirtualGroupingMode);

        // Edit with globalVirtualGroupingEnabled = true and switch to Disabled.
        ContainerEditorViewModel editEditor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            types,
            parents,
            created,
            created.ParentContainerId!.Value,
            lockParent: false,
            globalVirtualGroupingEnabled: true);
        Assert.Equal("Inherit global (On)", editEditor.VirtualGroupingChoices[0].Label);
        Assert.Equal(VirtualGroupingMode.Enabled, editEditor.SelectedVirtualGroupingChoice?.Mode);

        editEditor.SelectedVirtualGroupingChoice = editEditor.VirtualGroupingChoices
            .Single(choice => choice.Mode == VirtualGroupingMode.Disabled);
        await editEditor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editEditor.Result);
        NodeDetails updated = await Db.GetNodeAsync(createdId);
        Assert.Equal(VirtualGroupingMode.Disabled, updated.VirtualGroupingMode);

        // Edit again back to Inherit.
        ContainerEditorViewModel editBack = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            types,
            parents,
            updated,
            updated.ParentContainerId!.Value,
            lockParent: false,
            globalVirtualGroupingEnabled: true);
        editBack.SelectedVirtualGroupingChoice = editBack.VirtualGroupingChoices
            .Single(choice => choice.Mode == VirtualGroupingMode.Inherit);
        await editBack.SaveCommand.ExecuteAsync(null);

        Assert.Equal(VirtualGroupingMode.Inherit, (await Db.GetNodeAsync(createdId)).VirtualGroupingMode);
    }

    [Fact]
    public async Task SelectingVirtualGroupNode_PopulatesGroupDetailsDisablesItemCommandsAndMemberSelectExpandsGroup()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Storage Box", ReservedContainers.MainId);
        Guid item1 = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 2.5,
            minimumQuantity: 1,
            expiryDate: new DateOnly(2028, 1, 15),
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Clock.Advance(TimeSpan.FromMinutes(2));
        Guid item2 = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 3.5,
            minimumQuantity: 1,
            expiryDate: new DateOnly(2028, 1, 15),
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);

        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children);
        Assert.True(groupNode.IsVirtualGroup);
        Assert.False(groupNode.IsExpanded);

        App.ViewModel.SelectedNode = groupNode;
        await App.WaitForPathAsync("Storage Box / Beans");

        Assert.True(App.ViewModel.HasSelection);
        Assert.True(App.ViewModel.IsVirtualGroupSelected);
        Assert.False(App.ViewModel.IsStandardNodeSelected);
        Assert.False(App.ViewModel.CanConfigureContainerVirtualGrouping);

        Assert.False(App.ViewModel.EditCommand.CanExecute(null));
        Assert.False(App.ViewModel.DuplicateCommand.CanExecute(null));
        Assert.False(App.ViewModel.DeleteCommand.CanExecute(null));
        Assert.False(App.ViewModel.ConsumeCommand.CanExecute(null));

        Assert.Equal("2", App.ViewModel.SelectedGroupMemberCountText);
        Assert.Equal("6", App.ViewModel.SelectedGroupTotalQuantityText);
        Assert.Equal("1", App.ViewModel.SelectedMinimumQuantityText);
        Assert.Equal("2028-01-15", App.ViewModel.SelectedExpiryText);
        FieldValueDisplayViewModel brand = Assert.Single(App.ViewModel.SelectedFieldValues);
        Assert.Equal("Brand", brand.Name);
        Assert.Equal("Acme", brand.Value);

        Assert.Equal(2, App.ViewModel.SelectedGroupMembers.Count);
        Assert.Equal([item1, item2], App.ViewModel.SelectedGroupMembers.Select(member => member.Id).ToArray());

        // Selecting a member from the group panel expands the virtual group and selects that member.
        App.ViewModel.SelectedGroupMembers[1].SelectCommand.Execute(null);
        await TestApp.WaitForPropertyAsync(
            App.ViewModel,
            nameof(MainWindowViewModel.IsVirtualGroupSelected),
            () => !App.ViewModel.IsVirtualGroupSelected && App.ViewModel.IsStandardNodeSelected);

        Assert.True(groupNode.IsExpanded);
        Assert.NotNull(App.ViewModel.SelectedNode);
        Assert.False(App.ViewModel.SelectedNode!.IsVirtualGroup);
        Assert.Equal(item2, App.ViewModel.SelectedNode.Id);
        Assert.True(App.ViewModel.EditCommand.CanExecute(null));
        Assert.True(App.ViewModel.DuplicateCommand.CanExecute(null));
        Assert.True(App.ViewModel.DeleteCommand.CanExecute(null));
        Assert.True(App.ViewModel.ConsumeCommand.CanExecute(null));
    }

    [Fact]
    public async Task AddAndDuplicateIntoCollapsedGroup_RevealsAndSelectsMember_AndConsumeOrEditUpdatesOrDissolvesGroup()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Supply Box", ReservedContainers.MainId);
        Guid first = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 2,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);
        Clock.Advance(TimeSpan.FromMinutes(1));
        Guid second = await Db.AddItemAsync(
            "Beans",
            boxId,
            quantity: 3,
            fieldValues: [TestInventory.Text(TestInventory.BrandFieldId, "Acme")]);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);

        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children);
        Assert.True(groupNode.IsVirtualGroup);
        Assert.False(groupNode.IsExpanded);

        // Select the collapsed group; DefaultParentId uses the group's container.
        App.ViewModel.SelectedNode = groupNode;
        await App.WaitForPathAsync("Supply Box / Beans");

        // 1. Add a 3rd matching item -> expands the collapsed group and selects the new item.
        App.Dialogs.OnShowItemEditor = async editor =>
        {
            editor.SelectedItemType = editor.ItemTypes.Single(type => type.Id == TestInventory.CannedFoodTypeId);
            editor.Name = "Beans";
            editor.Quantity = 4m;
            editor.FieldRows.Single(row => row.Name == "Brand").TextValue = "Acme";
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };

        await App.ViewModel.AddItemCommand.ExecuteAsync(null);

        Assert.True(groupNode.IsExpanded);
        Assert.Equal(3, groupNode.GroupMemberCount);
        Assert.Equal(9, groupNode.Quantity);
        Assert.NotNull(App.ViewModel.SelectedNode);
        Assert.False(App.ViewModel.SelectedNode!.IsVirtualGroup);
        Guid third = App.ViewModel.SelectedNode.Id;
        Assert.NotEqual(first, third);
        Assert.NotEqual(second, third);

        // 2. Consume part of the 3rd item -> refreshes group total quantity.
        App.Dialogs.OnShowConsumeItem = _ => Task.FromResult<double?>(1.5);
        await App.ViewModel.ConsumeCommand.ExecuteAsync(null);

        Assert.Equal(3, groupNode.GroupMemberCount);
        Assert.Equal(7.5, groupNode.Quantity);

        // 3. Duplicate "Soup" directly -> forms and expands the "Soup" virtual group and selects the new copy.
        Guid soupOriginal = await Db.AddItemAsync("Soup", boxId, quantity: 1);
        await App.ViewModel.RefreshTreeCommand.ExecuteAsync(null);
        await App.SelectAsync(soupOriginal, "Soup");

        await App.ViewModel.DuplicateCommand.ExecuteAsync(null);

        InventoryNodeViewModel soupGroup = Assert.Single(
            boxNode.Children,
            child => child.IsVirtualGroup && child.Name == "Soup");
        Assert.True(soupGroup.IsExpanded);
        Assert.Equal(2, soupGroup.GroupMemberCount);
        Assert.NotNull(App.ViewModel.SelectedNode);
        Assert.False(App.ViewModel.SelectedNode!.IsVirtualGroup);
        Assert.NotEqual(soupOriginal, App.ViewModel.SelectedNode.Id);
        Assert.Equal("Soup", App.ViewModel.SelectedNode.Name);

        // 4. Consume entire selected "Soup" copy -> only 1 remains, so group dissolves back to singleton!
        App.Dialogs.OnShowConsumeItem = _ => Task.FromResult<double?>(1);
        await App.ViewModel.ConsumeCommand.ExecuteAsync(null);

        Assert.DoesNotContain(boxNode.Children, child => child.IsVirtualGroup && child.Name == "Soup");
        InventoryNodeViewModel remainingSoup = Assert.Single(
            boxNode.Children,
            child => !child.IsVirtualGroup && child.Name == "Soup");
        Assert.Equal(soupOriginal, remainingSoup.Id);

        // 5. Edit one member of a 2-item group to rename it -> group dissolves into two ungrouped items.
        await Db.Inventory.DeleteItemAsync(third);
        await App.ViewModel.RefreshTreeCommand.ExecuteAsync(null);
        InventoryNodeViewModel beansGroup = Assert.Single(
            boxNode.Children,
            child => child.IsVirtualGroup && child.Name == "Beans");
        beansGroup.IsExpanded = true;
        await App.SelectAsync(second, "Beans");

        App.Dialogs.OnShowItemEditor = async editor =>
        {
            editor.Name = "Black Beans";
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };

        await App.ViewModel.EditCommand.ExecuteAsync(null);

        Assert.DoesNotContain(boxNode.Children, child => child.IsVirtualGroup && child.Name == "Beans");
        Assert.Contains(boxNode.Children, child => !child.IsVirtualGroup && child.Id == first && child.Name == "Beans");
        Assert.Contains(boxNode.Children, child => !child.IsVirtualGroup && child.Id == second && child.Name == "Black Beans");
    }

    [Fact]
    public async Task CanMoveNode_AllowsVirtualGroupAsDragSourceToOtherContainers_AndRejectsDropTargetsSameParentAndRoot()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Box", ReservedContainers.MainId);
        Guid targetBoxId = await Db.AddContainerAsync("Target", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", boxId, quantity: 2);
        await Db.AddItemAsync("Beans", boxId, quantity: 3);
        Guid looseItemId = await Db.AddItemAsync("Rice", targetBoxId, quantity: 1);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        InventoryNodeViewModel targetBoxNode = App.FindNode(targetBoxId)!;
        InventoryNodeViewModel rootNode = App.FindNode(ReservedContainers.RootId)!;
        InventoryNodeViewModel unallocatedNode = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(boxNode);
        await TestApp.ExpandAsync(targetBoxNode);

        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children, child => child.IsVirtualGroup);
        InventoryNodeViewModel looseItemNode = App.FindNode(looseItemId)!;

        Assert.True(groupNode.CanDrag);
        Assert.False(groupNode.CanAcceptDrop);
        Assert.True(MainWindowViewModel.CanMoveNode(groupNode, targetBoxNode));
        Assert.True(MainWindowViewModel.CanMoveNode(groupNode, unallocatedNode));
        Assert.False(MainWindowViewModel.CanMoveNode(groupNode, boxNode));
        Assert.False(MainWindowViewModel.CanMoveNode(groupNode, rootNode));
        Assert.False(MainWindowViewModel.CanMoveNode(looseItemNode, groupNode));
        Assert.False(MainWindowViewModel.CanMoveNode(groupNode, groupNode));
    }

    [Fact]
    public async Task EditSelectedContainer_ChangingVirtualGroupingModeOnExpandedContainer_RefreshesChildren()
    {
        Guid boxId = await Db.AddContainerAsync("Editable Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Beans", boxId, quantity: 2);
        await Db.AddItemAsync("Beans", boxId, quantity: 3);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);

        Assert.Equal(2, boxNode.Children.Count);
        Assert.All(boxNode.Children, child => Assert.False(child.IsVirtualGroup));

        await App.SelectAsync(boxId, "Editable Box");

        App.Dialogs.OnShowContainerEditor = async editor =>
        {
            editor.SelectedVirtualGroupingChoice = editor.VirtualGroupingChoices
                .Single(choice => choice.Mode == VirtualGroupingMode.Enabled);
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };

        await App.ViewModel.EditCommand.ExecuteAsync(null);

        Assert.True(boxNode.IsExpanded);
        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children);
        Assert.True(groupNode.IsVirtualGroup);
        Assert.Equal(2, groupNode.GroupMemberCount);
    }

    [Fact]
    public async Task ToggleGlobalVirtualGroupingCommand_WhileSelectedItemJoinsGroup_ExpandsEnclosingGroup()
    {
        Guid boxId = await Db.AddContainerAsync("Focus Box", ReservedContainers.MainId);
        Guid firstBeans = await Db.AddItemAsync("Beans", boxId, quantity: 2);
        await Db.AddItemAsync("Beans", boxId, quantity: 4);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);
        await App.SelectAsync(firstBeans, "Beans");

        await App.ViewModel.ToggleGlobalVirtualGroupingCommand.ExecuteAsync(null);

        Assert.True(App.ViewModel.GlobalVirtualGroupingEnabled);
        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children);
        Assert.True(groupNode.IsVirtualGroup);
        Assert.True(groupNode.IsExpanded);
        Assert.NotNull(App.ViewModel.SelectedNode);
        Assert.Equal(firstBeans, App.ViewModel.SelectedNode!.Id);
    }

    [Fact]
    public async Task MoveNodeAsync_MovesVirtualGroupToTarget_SelectsDestinationGroupOrFallsBackToFirstItem()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid sourceId = await Db.AddContainerAsync("Source Box", ReservedContainers.MainId);
        Guid groupedTargetId = await Db.AddContainerAsync("Grouped Target", ReservedContainers.MainId);
        Guid ungroupedTargetId = await Db.AddContainerAsync("Ungrouped Target", ReservedContainers.MainId);
        await Db.VirtualGrouping.SetContainerModeAsync(ungroupedTargetId, VirtualGroupingMode.Disabled);

        Guid beans1 = await Db.AddItemAsync("Beans", sourceId, quantity: 2);
        Clock.Advance(TimeSpan.FromMinutes(1));
        Guid beans2 = await Db.AddItemAsync("Beans", sourceId, quantity: 3);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel sourceNode = App.FindNode(sourceId)!;
        InventoryNodeViewModel groupedTargetNode = App.FindNode(groupedTargetId)!;
        InventoryNodeViewModel ungroupedTargetNode = App.FindNode(ungroupedTargetId)!;
        await TestApp.ExpandAsync(sourceNode);

        InventoryNodeViewModel sourceGroup = Assert.Single(sourceNode.Children, child => child.IsVirtualGroup);

        // Rejected drop onto same container does nothing.
        await App.ViewModel.MoveNodeAsync(sourceGroup, sourceNode);
        Assert.Equal("The node is already in that container.", App.ViewModel.StatusMessage);
        Assert.Single(sourceNode.Children, child => child.IsVirtualGroup);

        // Drop onto target with virtual grouping enabled -> moves all items, expands target, selects new virtual group.
        await App.ViewModel.MoveNodeAsync(sourceGroup, groupedTargetNode);

        Assert.Empty(sourceNode.Children);
        Assert.True(groupedTargetNode.IsExpanded);
        InventoryNodeViewModel destinationGroup = Assert.Single(groupedTargetNode.Children, child => child.IsVirtualGroup);
        Assert.Same(destinationGroup, App.ViewModel.SelectedNode);
        Assert.True(App.ViewModel.IsVirtualGroupSelected);
        Assert.Equal("Moved 2 items in 'Beans' to 'Grouped Target'.", App.ViewModel.StatusMessage);
        Assert.Equal([beans1, beans2], destinationGroup.Children.Select(child => child.Id).ToArray());

        // Drop onto target with virtual grouping disabled -> falls back to selecting FirstMovedItemId.
        await App.ViewModel.MoveNodeAsync(destinationGroup, ungroupedTargetNode);

        Assert.Empty(groupedTargetNode.Children);
        Assert.True(ungroupedTargetNode.IsExpanded);
        Assert.Equal(2, ungroupedTargetNode.Children.Count);
        Assert.All(ungroupedTargetNode.Children, child => Assert.False(child.IsVirtualGroup));
        Assert.NotNull(App.ViewModel.SelectedNode);
        Assert.Equal(beans1, App.ViewModel.SelectedNode!.Id);
        Assert.Equal("Moved 2 items in 'Beans' to 'Ungrouped Target'.", App.ViewModel.StatusMessage);
    }

    [Fact]
    public async Task SelectedVirtualGroupMoveDropdown_PopulatesTargetsAndRelocatesGroup()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid sourceId = await Db.AddContainerAsync("Source Box", ReservedContainers.MainId);
        Guid targetId = await Db.AddContainerAsync("Target Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Bolts", sourceId, quantity: 4);
        await Db.AddItemAsync("Bolts", sourceId, quantity: 6);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel sourceNode = App.FindNode(sourceId)!;
        await TestApp.ExpandAsync(sourceNode);

        InventoryNodeViewModel groupNode = Assert.Single(sourceNode.Children, child => child.IsVirtualGroup);
        App.ViewModel.SelectedNode = groupNode;
        await App.WaitForPathAsync("Source Box / Bolts");

        Assert.Null(App.ViewModel.SelectedVirtualGroupMoveTarget);
        Assert.False(App.ViewModel.MoveSelectedVirtualGroupCommand.CanExecute(null));
        Assert.DoesNotContain(App.ViewModel.VirtualGroupMoveTargets, option => option.Id == sourceId);
        Assert.DoesNotContain(App.ViewModel.VirtualGroupMoveTargets, option => option.Id == ReservedContainers.RootId);
        ParentOption targetOption = Assert.Single(App.ViewModel.VirtualGroupMoveTargets, option => option.Id == targetId);

        App.ViewModel.SelectedVirtualGroupMoveTarget = targetOption;
        Assert.True(App.ViewModel.MoveSelectedVirtualGroupCommand.CanExecute(null));

        await App.ViewModel.MoveSelectedVirtualGroupCommand.ExecuteAsync(null);

        Assert.Empty(sourceNode.Children);
        InventoryNodeViewModel targetNode = App.FindNode(targetId)!;
        Assert.True(targetNode.IsExpanded);
        InventoryNodeViewModel movedGroup = Assert.Single(targetNode.Children, child => child.IsVirtualGroup);
        Assert.Same(movedGroup, App.ViewModel.SelectedNode);
        Assert.Equal(10, movedGroup.Quantity);
    }

    [Fact]
    public async Task GlobalAndPerContainerSortCommands_RefreshExpandedContainerOrderIncludingVirtualGroupsAndUndatedLast()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await Db.AddContainerAsync("Sorted Box", ReservedContainers.MainId);

        // Group "Water" expires 2029-05-01; item "Beans" expires 2027-02-01; item "Torch" is undated.
        await Db.AddItemAsync("Water", boxId, quantity: 1, expiryDate: new DateOnly(2029, 5, 1));
        await Db.AddItemAsync("Water", boxId, quantity: 1, expiryDate: new DateOnly(2029, 5, 1));
        await Db.AddItemAsync("Beans", boxId, quantity: 1, expiryDate: new DateOnly(2027, 2, 1));
        await Db.AddItemAsync("Torch", boxId, typeId: TestInventory.LightingTypeId, quantity: 1, expiryDate: null);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);

        // Default: Name Ascending -> Beans, Torch, Water
        Assert.Equal(["Beans", "Torch", "Water"], boxNode.Children.Select(c => c.Name).ToArray());
        Assert.Equal(ItemSortField.Name, App.ViewModel.GlobalItemSortField);
        Assert.Equal(SortDirection.Ascending, App.ViewModel.GlobalItemSortDirection);

        // Global ExpiryDate Ascending -> Beans (2027), Water (2029), Torch (undated last)
        await App.ViewModel.SetGlobalItemSortFieldExpiryCommand.ExecuteAsync(null);
        Assert.Equal(ItemSortField.ExpiryDate, App.ViewModel.GlobalItemSortField);
        Assert.Equal(["Beans", "Water", "Torch"], boxNode.Children.Select(c => c.Name).ToArray());

        // Toggle global direction to Descending -> Water (2029), Beans (2027), Torch (still undated last)
        await App.ViewModel.ToggleGlobalItemSortDirectionCommand.ExecuteAsync(null);
        Assert.Equal(SortDirection.Descending, App.ViewModel.GlobalItemSortDirection);
        Assert.Equal("Desc", App.ViewModel.GlobalSortDirectionLabel);
        Assert.Equal(["Water", "Beans", "Torch"], boxNode.Children.Select(c => c.Name).ToArray());

        // Select box and inspect summary & per-container overrides
        await App.SelectAsync(boxId, "Sorted Box");
        Assert.Equal("Item sort: Inherit (Expiry date, Descending)", App.ViewModel.SelectedContainerSortSummaryText);

        // Set container field to Name (direction still Inherit -> Descending) -> Water, Torch, Beans
        await App.ViewModel.SetSelectedContainerItemSortNameCommand.ExecuteAsync(null);
        Assert.Equal(ContainerItemSortField.Name, App.ViewModel.SelectedContainerItemSortField);
        Assert.Equal("Item sort: Name, Inherit (Descending)", App.ViewModel.SelectedContainerSortSummaryText);
        Assert.Equal(["Water", "Torch", "Beans"], boxNode.Children.Select(c => c.Name).ToArray());

        // Set container direction to Ascending -> Beans, Torch, Water
        await App.ViewModel.SetSelectedContainerItemSortDirectionAscendingCommand.ExecuteAsync(null);
        Assert.Equal(ContainerSortDirection.Ascending, App.ViewModel.SelectedContainerItemSortDirection);
        Assert.Equal("Item sort: Name, Ascending", App.ViewModel.SelectedContainerSortSummaryText);
        Assert.Equal(["Beans", "Torch", "Water"], boxNode.Children.Select(c => c.Name).ToArray());

        // Root cannot configure container sort
        await App.SelectAsync(ReservedContainers.RootId, ReservedContainers.RootName);
        Assert.False(App.ViewModel.SetSelectedContainerItemSortNameCommand.CanExecute(null));
    }

    [Fact]
    public async Task ContainerEditorViewModel_PersistsSortFieldsAndEditRefreshesExpandedContainerOrder()
    {
        Guid boxId = await Db.AddContainerAsync("Editor Sort Box", ReservedContainers.MainId);
        await Db.AddItemAsync("Zebra", boxId, quantity: 1, expiryDate: new DateOnly(2027, 1, 1));
        await Db.AddItemAsync("Apple", boxId, quantity: 1, expiryDate: new DateOnly(2029, 1, 1));

        await Db.ItemSort.SetGlobalSortAsync(ItemSortField.ExpiryDate, SortDirection.Descending);

        IReadOnlyList<ContainerTypeDetails> types = await Db.Types.GetContainerTypesAsync();
        IReadOnlyList<ParentOption> parents = ParentOptionFactory.Build(await Db.Tree.GetContainerChoicesAsync());

        // Standalone create editor reflects global labels and saves chosen sort settings.
        ContainerEditorViewModel createEditor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            types,
            parents,
            existing: null,
            ReservedContainers.MainId,
            lockParent: false,
            globalVirtualGroupingEnabled: false,
            globalItemSortField: ItemSortField.ExpiryDate,
            globalItemSortDirection: SortDirection.Descending)
        {
            Name = "Custom Sorted Box",
        };
        createEditor.SelectedContainerType = types.Single(type => type.Name == "Box");
        createEditor.FieldRows.Single(row => row.Name == "Label").TextValue = "CS-1";
        Assert.Equal("Inherit global (Expiry date)", createEditor.ItemSortFieldChoices[0].Label);
        Assert.Equal("Inherit global (Descending)", createEditor.ItemSortDirectionChoices[0].Label);
        createEditor.SelectedItemSortFieldChoice = createEditor.ItemSortFieldChoices
            .Single(choice => choice.Field == ContainerItemSortField.MaintenanceDate);
        createEditor.SelectedItemSortDirectionChoice = createEditor.ItemSortDirectionChoices
            .Single(choice => choice.Direction == ContainerSortDirection.Ascending);

        await createEditor.SaveCommand.ExecuteAsync(null);
        Assert.NotNull(createEditor.Result);
        NodeDetails created = await Db.GetNodeAsync(createEditor.Result!.NodeId);
        Assert.Equal(ContainerItemSortField.MaintenanceDate, created.ItemSortField);
        Assert.Equal(ContainerSortDirection.Ascending, created.ItemSortDirection);

        // Editing expanded box in MainWindowViewModel refreshes children in the new order.
        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = App.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);
        // Global is ExpiryDate Descending -> Apple (2029) before Zebra (2027)
        Assert.Equal(["Apple", "Zebra"], boxNode.Children.Select(c => c.Name).ToArray());

        await App.SelectAsync(boxId, "Editor Sort Box");
        App.Dialogs.OnShowContainerEditor = async editor =>
        {
            editor.SelectedItemSortFieldChoice = editor.ItemSortFieldChoices
                .Single(choice => choice.Field == ContainerItemSortField.Name);
            editor.SelectedItemSortDirectionChoice = editor.ItemSortDirectionChoices
                .Single(choice => choice.Direction == ContainerSortDirection.Descending);
            await editor.SaveCommand.ExecuteAsync(null);
            return editor.Result is not null;
        };

        await App.ViewModel.EditCommand.ExecuteAsync(null);
        // Name Descending -> Zebra before Apple
        Assert.Equal(["Zebra", "Apple"], boxNode.Children.Select(c => c.Name).ToArray());
    }

    [Fact]
    public async Task AddContainerCommand_UnderNonDefaultGlobalSort_UsesCurrentGlobalSortLabels()
    {
        await Db.ItemSort.SetGlobalSortAsync(ItemSortField.ExpiryDate, SortDirection.Descending);
        await App.InitializeAsync();
        await App.SelectAsync(ReservedContainers.MainId, ReservedContainers.MainName);

        string? capturedFieldLabel = null;
        string? capturedDirectionLabel = null;
        App.Dialogs.OnShowContainerEditor = editor =>
        {
            capturedFieldLabel = editor.ItemSortFieldChoices[0].Label;
            capturedDirectionLabel = editor.ItemSortDirectionChoices[0].Label;
            return Task.FromResult(false);
        };

        await App.ViewModel.AddContainerCommand.ExecuteAsync(null);

        Assert.Equal("Inherit global (Expiry date)", capturedFieldLabel);
        Assert.Equal("Inherit global (Descending)", capturedDirectionLabel);
    }

    [Fact]
    public async Task SelectedVirtualGroupMoveDropdown_IntoLoadedTargetUnderCollapsedAncestor_ExpandsAllAncestors()
    {
        await Db.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid sourceId = await Db.AddContainerAsync("Source Box", ReservedContainers.MainId);
        Guid outerId = await Db.AddContainerAsync("Outer Room", ReservedContainers.MainId);
        Guid innerTargetId = await Db.AddContainerAsync("Inner Shelf", outerId);
        await Db.AddItemAsync("Bolts", sourceId, quantity: 2);
        await Db.AddItemAsync("Bolts", sourceId, quantity: 3);

        await App.InitializeAsync();
        await TestApp.ExpandAsync(App.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel sourceNode = App.FindNode(sourceId)!;
        InventoryNodeViewModel outerNode = App.FindNode(outerId)!;
        await TestApp.ExpandAsync(sourceNode);
        await TestApp.ExpandAsync(outerNode);
        InventoryNodeViewModel innerTargetNode = App.FindNode(innerTargetId)!;
        await TestApp.ExpandAsync(innerTargetNode);

        // Collapse outer ancestor while innerTargetNode remains loaded in the tree.
        outerNode.IsExpanded = false;
        innerTargetNode.IsExpanded = false;

        InventoryNodeViewModel groupNode = Assert.Single(sourceNode.Children, child => child.IsVirtualGroup);
        App.ViewModel.SelectedNode = groupNode;
        await App.WaitForPathAsync("Source Box / Bolts");

        ParentOption targetOption = Assert.Single(App.ViewModel.VirtualGroupMoveTargets, option => option.Id == innerTargetId);
        App.ViewModel.SelectedVirtualGroupMoveTarget = targetOption;
        await App.ViewModel.MoveSelectedVirtualGroupCommand.ExecuteAsync(null);

        Assert.True(outerNode.IsExpanded);
        Assert.True(innerTargetNode.IsExpanded);
        InventoryNodeViewModel movedGroup = Assert.Single(innerTargetNode.Children, child => child.IsVirtualGroup);
        Assert.Same(movedGroup, App.ViewModel.SelectedNode);
    }

    [Fact]
    public async Task InventoryNodeViewModel_HasCustomPluralIcon_IsTrueOnlyForVirtualGroupsWithPluralPath_AndNotifiesOnChanges()
    {
        IReadOnlyList<InventoryProfileDefinition> embedded = InventoryProfileLoader.LoadEmbeddedProfiles();
        ProfileIconDefinition pluralIcon = ProfileIconLoader.LoadFromJson(
            "dual-prism",
            """
            {
              "label": "Dual Prism",
              "viewBox": 24,
              "path": "M12 3L3 20h18L12 3z",
              "pluralPath": "M9 3L2 16h14L9 3z M15 7L8 20h14L15 7z"
            }
            """,
            "optics-lab",
            isBuiltIn: false);
        ProfileIconDefinition singleOnlyIcon = ProfileIconLoader.LoadFromJson(
            "single-lens",
            """
            {
              "label": "Single Lens",
              "viewBox": 24,
              "path": "M4 12h16"
            }
            """,
            "optics-lab",
            isBuiltIn: false);

        InventoryProfileDefinition opticsProfile = new(
            "optics-lab",
            "Optics Lab",
            "Optical tools.",
            DisplayOrder: 40,
            IsBuiltIn: false,
            ItemTypes:
            [
                new ProfileItemTypeDefinition(
                    StableIds.Create("item-type", "Prisms"),
                    "Prisms",
                    ItemKind.Equipment,
                    DisplayOrder: 1,
                    IconKey: "optics-lab/dual-prism",
                    IsBuiltIn: false,
                    Fields: [],
                    ProfileKeys: ["optics-lab"]),
                new ProfileItemTypeDefinition(
                    StableIds.Create("item-type", "Lenses"),
                    "Lenses",
                    ItemKind.Equipment,
                    DisplayOrder: 2,
                    IconKey: "optics-lab/single-lens",
                    IsBuiltIn: false,
                    Fields: [],
                    ProfileKeys: ["optics-lab"]),
            ],
            ContainerTypes: [])
        {
            Icons = [pluralIcon, singleOnlyIcon],
        };
        InventoryProfileCatalog catalog = InventoryProfileCatalog.FromDefinitions(
            [.. embedded, opticsProfile],
            throwOnConflict: true);

        await using TestDatabase customDb = await TestDatabase.CreateWithProfileAsync("optics-lab", Clock, catalog);
        await customDb.VirtualGrouping.SetGlobalEnabledAsync(true);

        IReadOnlyList<ItemTypeDetails> itemTypes = await customDb.Types.GetItemTypesAsync();
        Guid prismTypeId = itemTypes.Single(type => type.Name == "Prisms").Id;
        Guid lensTypeId = itemTypes.Single(type => type.Name == "Lenses").Id;

        Guid boxId = await customDb.AddContainerAsync("Optics Case", ReservedContainers.MainId);
        await customDb.AddItemAsync("Prism", boxId, prismTypeId, quantity: 1);
        await customDb.AddItemAsync("Prism", boxId, prismTypeId, quantity: 2);
        await customDb.AddItemAsync("Lens", boxId, lensTypeId, quantity: 1);
        await customDb.AddItemAsync("Lens", boxId, lensTypeId, quantity: 2);
        Guid singlePrismId = await customDb.AddItemAsync("Solo Prism", boxId, prismTypeId, quantity: 1);

        await using TestApp app = TestApp.Create(customDb, profileCatalog: catalog);
        await app.InitializeAsync();
        await TestApp.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = app.FindNode(boxId)!;
        await TestApp.ExpandAsync(boxNode);

        InventoryNodeViewModel prismGroup = boxNode.Children.Single(child => child.IsVirtualGroup && child.Name == "Prism");
        InventoryNodeViewModel lensGroup = boxNode.Children.Single(child => child.IsVirtualGroup && child.Name == "Lens");
        InventoryNodeViewModel singlePrism = boxNode.Children.Single(child => !child.IsVirtualGroup && child.Id == singlePrismId);

        Assert.False(boxNode.HasCustomPluralIcon);
        Assert.False(singlePrism.HasCustomPluralIcon);
        Assert.False(lensGroup.HasCustomPluralIcon);
        Assert.True(prismGroup.HasCustomPluralIcon);

        List<string?> changedProperties = [];
        lensGroup.PropertyChanged += (_, args) => changedProperties.Add(args.PropertyName);

        lensGroup.TypeIconKey = "optics-lab/dual-prism";
        Assert.True(lensGroup.HasCustomPluralIcon);
        Assert.Contains(nameof(InventoryNodeViewModel.HasCustomPluralIcon), changedProperties);

        changedProperties.Clear();
        lensGroup.TypeIconKey = null;
        lensGroup.TypeName = "Unknown Type";
        Assert.False(lensGroup.HasCustomPluralIcon);
        Assert.Contains(nameof(InventoryNodeViewModel.HasCustomPluralIcon), changedProperties);
    }
}

/// <summary>
/// Headless Avalonia UI verification for the Virtual Item Grouping views:
/// the container editor's grouping selector and the main window's virtual
/// group badge and details pane.
/// </summary>
[Collection("Headless UI tests")]
public sealed class VirtualGroupingHeadlessTests
{
    [AvaloniaFact]
    public async Task ContainerEditorWindow_BindsVirtualGroupingSelectorAndPersistsSelection()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        ContainerEditorViewModel editor = new(
            database.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await database.Types.GetContainerTypesAsync(),
            ParentOptionFactory.Build(await database.Tree.GetContainerChoicesAsync()),
            existing: null,
            ReservedContainers.MainId,
            lockParent: false,
            globalVirtualGroupingEnabled: true)
        {
            Name = "Headless Grouped Box",
        };
        editor.SelectedContainerType = editor.ContainerTypes.Single(type => type.Name == "Box");
        editor.FieldRows.Single(row => row.Name == "Label").TextValue = "HG-1";

        ContainerEditorWindow window = new() { DataContext = editor };
        editor.CloseRequested += saved =>
        {
            if (window.IsVisible)
            {
                window.Close(saved);
            }
        };

        window.Show();
        window.UpdateLayout();

        try
        {
            ComboBox combo = window.GetVisualDescendants()
                .OfType<ComboBox>()
                .Single(control => AutomationProperties.GetName(control) == "Virtual item grouping");

            combo.SelectedIndex = 1; // Always group identical items
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(VirtualGroupingMode.Enabled, editor.SelectedVirtualGroupingChoice?.Mode);
            await editor.SaveCommand.ExecuteAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.NotNull(editor.Result);
            Assert.Equal(
                VirtualGroupingMode.Enabled,
                (await database.GetNodeAsync(editor.Result!.NodeId)).VirtualGroupingMode);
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
    public async Task MainWindow_RendersVirtualGroupBadgeAndDetailsPane()
    {
        await using TestApp app = await TestApp.CreateAsync();
        await app.Database.VirtualGrouping.SetGlobalEnabledAsync(true);
        Guid boxId = await app.Database.AddContainerAsync("Workshop Box", ReservedContainers.MainId);
        await app.Database.AddItemAsync("M4 Bolt", boxId, quantity: 10);
        await app.Database.AddItemAsync("M4 Bolt", boxId, quantity: 15);
        await app.InitializeAsync();

        await using HeadlessMainWindow harness = await HeadlessMainWindow.ShowAsync(app);
        await harness.ExpandAsync(app.FindNode(ReservedContainers.MainId)!);
        InventoryNodeViewModel boxNode = app.FindNode(boxId)!;
        await harness.ExpandAsync(boxNode);

        InventoryNodeViewModel groupNode = Assert.Single(boxNode.Children, child => child.IsVirtualGroup);
        TreeViewItem groupItem = harness.FindItem(groupNode);

        Assert.Contains(
            groupItem.GetVisualDescendants().OfType<TextBlock>(),
            tb => tb.Text == "2 items");

        harness.Tree.SelectedItem = groupNode;
        await harness.PumpAsync();
        await app.WaitForPathAsync("Workshop Box / M4 Bolt");
        await harness.PumpAsync();

        Assert.Contains(
            harness.Window.GetVisualDescendants().OfType<TextBlock>(),
            tb => tb.IsEffectivelyVisible && tb.Text == "VIRTUAL GROUP");
        Assert.Contains(
            harness.Window.GetVisualDescendants().OfType<TextBlock>(),
            tb => tb.IsEffectivelyVisible && tb.Text == "Grouped items");
    }
}
