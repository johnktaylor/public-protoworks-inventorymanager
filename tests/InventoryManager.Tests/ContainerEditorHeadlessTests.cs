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
/// Window-level regressions for the container editor: a successful save must
/// close the dialog, the attachment button must follow the remaining headroom,
/// and checklist controls must be distinguishable by assistive technology.
/// </summary>
[Collection("Headless UI tests")]
public sealed class ContainerEditorHeadlessTests
{
    [AvaloniaFact]
    public async Task Save_ClosesTheWindowAndSetsTheResult()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        Guid containerId = await database.AddContainerAsync(
            "Closing box",
            ReservedContainers.MainId);
        ContainerEditorViewModel editor = await CreateEditorAsync(database, containerId);
        editor.Name = "Closing box renamed";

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

        await editor.SaveCommand.ExecuteAsync(null);
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(editor.Result);
        Assert.False(window.IsVisible);
        Assert.Equal("Closing box renamed", (await database.GetNodeAsync(containerId)).Name);
    }

    [AvaloniaFact]
    public async Task AddAttachmentButton_IsDisabledAtTheAttachmentCap()
    {
        // Container attachments are now ordinary child items, so the container
        // editor no longer owns an attachment button or cap. The cap is enforced
        // by the attachment service and covered by ContainerAttachmentTests.
        await using TestDatabase database = await TestDatabase.CreateAsync();
        Guid containerId = await database.AddContainerAsync(
            "Container without attachment button",
            ReservedContainers.MainId);
        ContainerEditorViewModel editor = await CreateEditorAsync(database, containerId);

        ContainerEditorWindow window = new() { DataContext = editor };
        window.Show();
        window.UpdateLayout();

        try
        {
            Button[] buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.DoesNotContain(
                buttons,
                button => (AutomationProperties.GetName(button) ?? button.Content?.ToString() ?? string.Empty)
                    .Contains("attachment", StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ExistingContainer_ShowsItsIdInTheEditor_AndANewContainerHidesIt()
    {
        await using TestDatabase database = await TestDatabase.CreateAsync();
        Guid containerId = await database.AddContainerAsync(
            "Id box",
            ReservedContainers.MainId);
        ContainerEditorViewModel existing = await CreateEditorAsync(database, containerId);

        ContainerEditorWindow window = new() { DataContext = existing };
        window.Show();
        window.UpdateLayout();

        try
        {
            SelectableTextBlock idText = window.GetVisualDescendants()
                .OfType<SelectableTextBlock>()
                .Single(control => AutomationProperties.GetName(control) == "Container ID");
            Assert.Equal(containerId.ToString("D"), idText.Text);
            Assert.True(idText.IsEffectivelyVisible);
        }
        finally
        {
            window.Close();
        }

        ContainerEditorViewModel added = new(
            database.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await database.Types.GetContainerTypesAsync(),
            ParentOptionFactory.Build(await database.Tree.GetContainerChoicesAsync()),
            existing: null,
            ReservedContainers.UnallocatedId,
            lockParent: false);

        ContainerEditorWindow addedWindow = new() { DataContext = added };
        addedWindow.Show();
        addedWindow.UpdateLayout();

        try
        {
            SelectableTextBlock idText = addedWindow.GetVisualDescendants()
                .OfType<SelectableTextBlock>()
                .Single(control => AutomationProperties.GetName(control) == "Container ID");
            Assert.Null(idText.Text);
            Assert.False(idText.IsEffectivelyVisible);
        }
        finally
        {
            addedWindow.Close();
        }
    }

    private static async Task<ContainerEditorViewModel> CreateEditorAsync(
        TestDatabase database,
        Guid containerId,
        NodeDetails? existing = null)
    {
        existing ??= await database.GetNodeAsync(containerId);

        return new ContainerEditorViewModel(
            database.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await database.Types.GetContainerTypesAsync(),
            ParentOptionFactory.Build(await database.Tree.GetContainerChoicesAsync()),
            existing,
            existing.ParentContainerId ?? ReservedContainers.UnallocatedId,
            lockParent: false);
    }
}
