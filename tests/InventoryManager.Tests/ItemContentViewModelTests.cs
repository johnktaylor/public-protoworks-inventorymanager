using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Tests.Support;
using InventoryManager.ViewModels;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The item editor and the read-only details pane for Note, List, and
/// Attachment items. View models are driven directly; no view is created, and
/// the attachment store is a recording fake.
/// </summary>
public sealed class ItemContentViewModelTests : ViewModelTest
{
    [Fact]
    public async Task ItemEditor_ForAStoredNoteItem_LoadsTheTextAndHidesInventoryFields()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.UnallocatedId);
        Guid noteId = await CreateNoteAsync(containerId, "Loaded notes");

        ItemEditorViewModel editor = await CreateEditorAsync(await Db.GetNodeAsync(noteId));

        Assert.Equal("Loaded notes", editor.Notes);
        Assert.True(editor.IsNoteItem);
        Assert.False(editor.ShowInventoryFields);
        Assert.Empty(editor.ListItems);
        Assert.Empty(editor.Attachments);
        Assert.Equal([ItemKindChoice.For(ItemKind.Note)], editor.KindChoices);
    }

    [Fact]
    public async Task ItemEditor_KindChoices_OfferContentKindsOnlyForNewItems()
    {
        ItemEditorViewModel newEditor = await CreateNewEditorAsync(ItemKind.Food);
        Assert.Equal(ItemKindChoice.All, newEditor.KindChoices);

        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);
        ItemEditorViewModel existingEditor = await CreateEditorAsync(await Db.GetNodeAsync(itemId));

        // An existing ordinary item cannot be retyped to a content kind, so
        // offering one would only produce an error on save.
        Assert.Equal(ItemKindChoice.UserSelectable, existingEditor.KindChoices);
    }

    [Fact]
    public async Task ItemEditor_ForAStoredListItem_LoadsOrderedEntries()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.UnallocatedId);
        Guid listId = await CreateListAsync(containerId);

        ItemEditorViewModel editor = await CreateEditorAsync(await Db.GetNodeAsync(listId));

        Assert.True(editor.IsListItem);
        Assert.False(editor.ShowInventoryFields);
        Assert.Equal(["First", "Second"], editor.ListItems.Select(row => row.Text).ToArray());
        Assert.Equal([false, true], editor.ListItems.Select(row => row.IsChecked).ToArray());
        Assert.All(editor.ListItems, row => Assert.NotNull(row.Id));
    }

    [Fact]
    public async Task ItemEditor_ForAStoredAttachmentItem_LoadsMetadata()
    {
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.UnallocatedId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "loaded.txt", null, new MemoryStream(new byte[2048]));
        Guid itemId = added.Id;

        ItemEditorViewModel editor = await CreateEditorAsync(await Db.GetNodeAsync(itemId));

        Assert.True(editor.IsAttachmentItem);
        Assert.False(editor.ShowInventoryFields);
        ItemAttachmentViewModel attachment = Assert.Single(editor.Attachments);
        Assert.Equal("loaded.txt", attachment.FileName);
        Assert.Equal("2 KiB", attachment.SizeText);
        Assert.Null(editor.PendingAttachmentFileName);
    }

    [Fact]
    public async Task AddListItem_TrimsTheTextAddsAnUncheckedRowAndClearsTheInput()
    {
        ItemEditorViewModel editor = await CreateNewEditorAsync(ItemKind.List);

        Assert.False(editor.AddListItemCommand.CanExecute(null));
        editor.NewListItemText = "  Water  ";
        Assert.True(editor.AddListItemCommand.CanExecute(null));

        editor.AddListItemCommand.Execute(null);

        ItemListEntryEditorViewModel row = Assert.Single(editor.ListItems);
        Assert.Equal("Water", row.Text);
        Assert.False(row.IsChecked);
        Assert.Null(row.Id);
        Assert.Equal(string.Empty, editor.NewListItemText);
        Assert.False(editor.AddListItemCommand.CanExecute(null));
    }

    [Fact]
    public async Task ChecklistRowCommands_ReorderAndRemoveRows()
    {
        ItemEditorViewModel editor = await CreateNewEditorAsync(ItemKind.List);

        foreach (string text in new[] { "A", "B", "C" })
        {
            editor.NewListItemText = text;
            editor.AddListItemCommand.Execute(null);
        }

        editor.ListItems[2].MoveUpCommand.Execute(null);
        Assert.Equal(["A", "C", "B"], editor.ListItems.Select(row => row.Text).ToArray());

        editor.ListItems[0].MoveDownCommand.Execute(null);
        Assert.Equal(["C", "A", "B"], editor.ListItems.Select(row => row.Text).ToArray());

        editor.ListItems.Single(row => row.Text == "A").RemoveCommand.Execute(null);
        Assert.Equal(["C", "B"], editor.ListItems.Select(row => row.Text).ToArray());

        editor.ListItems[0].MoveUpCommand.Execute(null);
        editor.ListItems[^1].MoveDownCommand.Execute(null);
        Assert.Equal(["C", "B"], editor.ListItems.Select(row => row.Text).ToArray());
    }

    [Fact]
    public async Task ChecklistRows_ExposePositionSpecificAutomationNames()
    {
        ItemEditorViewModel editor = await CreateNewEditorAsync(ItemKind.List);

        foreach (string text in new[] { "A", "B" })
        {
            editor.NewListItemText = text;
            editor.AddListItemCommand.Execute(null);
        }

        Assert.Equal("Checklist entry 1", editor.ListItems[0].EntryAutomationName);
        Assert.Equal("Checklist entry 2", editor.ListItems[1].EntryAutomationName);
        Assert.Equal("Move entry 2 up", editor.ListItems[1].MoveUpAutomationName);
        Assert.Equal("Remove entry 1", editor.ListItems[0].RemoveAutomationName);

        editor.ListItems[1].MoveUpCommand.Execute(null);

        Assert.Equal("Checklist entry 2", editor.ListItems[1].EntryAutomationName);
        Assert.Equal("Checklist entry 1", editor.ListItems[0].EntryAutomationName);
    }

    [Fact]
    public async Task Save_NewNoteItem_PersistsTheText()
    {
        ItemEditorViewModel editor = await CreateNewEditorAsync(ItemKind.Note);
        editor.Name = "New notes";
        editor.Notes = "Stored note text";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.ValidationMessage);
        Assert.NotNull(editor.Result);
        NodeDetails saved = await Db.GetNodeAsync(editor.Result.NodeId);
        Assert.Equal(ItemKind.Note, saved.ItemKind);
        Assert.Equal("Stored note text", saved.NoteText);
        Assert.Null(saved.ExpiryDate);
        Assert.Null(saved.MaintenanceDate);
    }

    [Fact]
    public async Task Save_ExistingNoteItem_ReplacesAndClearsTheText()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.UnallocatedId);
        Guid noteId = await CreateNoteAsync(containerId, "Original");
        ItemEditorViewModel editor = await CreateEditorAsync(await Db.GetNodeAsync(noteId));
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        editor.Notes = "Replacement";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Equal("Replacement", (await Db.GetNodeAsync(noteId)).NoteText);

        // The dialog closes on save, so clearing happens in a freshly opened
        // editor with the current concurrency token.
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        ItemEditorViewModel reopened = await CreateEditorAsync(await Db.GetNodeAsync(noteId));
        reopened.Notes = string.Empty;
        await reopened.SaveCommand.ExecuteAsync(null);

        Assert.Null((await Db.GetNodeAsync(noteId)).NoteText);
    }

    [Fact]
    public async Task Save_ExistingNoteItem_AfterAnExternalEdit_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.UnallocatedId);
        Guid noteId = await CreateNoteAsync(containerId, "Original");
        NodeDetails details = await Db.GetNodeAsync(noteId);
        ItemEditorViewModel editor = await CreateEditorAsync(details);

        // Another writer (for example the MCP host) edits while the dialog is open.
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            noteId,
            details.Name,
            details.TypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: "External notes"));

        editor.Notes = "Dialog notes";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Result);
        Assert.Equal("The node changed since it was read. Reload and try again.", editor.ValidationMessage);
        Assert.Equal("External notes", (await Db.GetNodeAsync(noteId)).NoteText);
    }

    [Fact]
    public async Task Save_ExistingListItem_PersistsTheReorderedAndRetoggledEntries()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.UnallocatedId);
        Guid listId = await CreateListAsync(containerId);
        ItemEditorViewModel editor = await CreateEditorAsync(await Db.GetNodeAsync(listId));
        Db.Clock.Advance(TimeSpan.FromMinutes(1));

        editor.ListItems[1].MoveUpCommand.Execute(null);
        editor.ListItems[0].IsChecked = true;

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(editor.Result);
        NodeDetails saved = await Db.GetNodeAsync(listId);
        Assert.Equal(["Second", "First"], saved.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([true, false], saved.ListEntries!.Select(item => item.IsChecked).ToArray());
        Assert.Equal([0, 1], saved.ListEntries!.Select(item => item.DisplayOrder).ToArray());
    }

    [Fact]
    public async Task Save_NewAttachmentItem_WithoutAFile_IsRejected()
    {
        ItemEditorViewModel editor = await CreateNewEditorAsync(ItemKind.Attachment);
        editor.Name = "Loose file";

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Result);
        Assert.Contains("Choose a file to attach", editor.ValidationMessage);
    }

    [Fact]
    public async Task Save_NewAttachmentItem_CreatesItFromTheChosenFile()
    {
        byte[] bytes = [1, 2, 3, 4, 5];
        FakeItemAttachmentService attachments = new();
        FakeFilePickerService files = new()
        {
            AttachmentPath = WriteTempFile("survival-kit.txt", bytes),
        };
        ItemEditorViewModel editor = await CreateNewEditorAsync(
            ItemKind.Attachment,
            attachments,
            files);

        await editor.ChooseAttachmentFileCommand.ExecuteAsync(null);

        Assert.Equal("survival-kit.txt", editor.PendingAttachmentFileName);
        Assert.Equal("survival-kit.txt", editor.Name);

        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.ValidationMessage);
        Assert.NotNull(editor.Result);
        FakeItemAttachmentService.AddCall call = Assert.Single(attachments.Adds);
        Assert.Equal(ReservedContainers.UnallocatedId, call.ContainerId);
        Assert.Equal("survival-kit.txt", call.FileName);
        Assert.Equal(bytes, call.Content);
        Assert.Equal("survival-kit.txt", call.ItemName);
    }

    [Fact]
    public async Task Save_NewAttachmentItem_WhenTheServiceRejectsTheFile_ShowsTheMessage()
    {
        FakeItemAttachmentService attachments = new()
        {
            AddFailure = new InventoryRuleException("The container is full."),
        };
        FakeFilePickerService files = new()
        {
            AttachmentPath = WriteTempFile("rejected.txt", [1, 2]),
        };
        ItemEditorViewModel editor = await CreateNewEditorAsync(
            ItemKind.Attachment,
            attachments,
            files);

        await editor.ChooseAttachmentFileCommand.ExecuteAsync(null);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.Result);
        Assert.Equal("The container is full.", editor.ValidationMessage);
    }

    [Fact]
    public async Task Save_ExistingAttachmentItem_WithAReplacement_ReplacesBytesAndRenames()
    {
        byte[] original = [1, 2, 3];
        byte[] replacement = [9, 8, 7, 6];
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.UnallocatedId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.txt", null, new MemoryStream(original));

        FakeItemAttachmentService attachments = new();
        attachments.Stored.Add(added);
        attachments.Contents[added.Id] = original;
        FakeFilePickerService files = new()
        {
            AttachmentPath = WriteTempFile("replacement.txt", replacement),
        };
        ItemEditorViewModel editor = await CreateEditorAsync(
            await Db.GetNodeAsync(added.Id),
            attachments,
            files);

        editor.Name = "Renamed attachment";
        await editor.ChooseAttachmentFileCommand.ExecuteAsync(null);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.ValidationMessage);
        Assert.NotNull(editor.Result);
        FakeItemAttachmentService.ReplaceCall call = Assert.Single(attachments.Replaces);
        Assert.Equal(added.Id, call.ItemId);
        Assert.Equal("Renamed attachment", call.ItemName);
        Assert.Equal("replacement.txt", call.FileName);
        Assert.Equal(replacement, call.Content);
    }

    [Fact]
    public async Task SaveAttachmentAs_WritesTheStoredBytesToTheChosenPath()
    {
        NodeDetails existing = await Db.GetNodeAsync(ReservedContainers.MainId);
        byte[] bytes = [7, 14, 21, 28];
        ItemAttachmentView stored = new(
            Guid.NewGuid(),
            existing.Id,
            "manual.pdf",
            "application/pdf",
            bytes.Length,
            ItemContentRules.ComputeSha256(bytes),
            Clock.GetUtcNow());
        FakeItemAttachmentService attachments = new();
        attachments.Stored.Add(stored);
        attachments.Contents[stored.Id] = bytes;
        string destination = Path.Combine(Db.Directory, "saved", "manual.pdf");
        FakeFilePickerService files = new() { AttachmentSavePath = destination };
        ItemEditorViewModel editor = await CreateEditorAsync(
            NewAttachmentNodeDetails(existing.Id, stored),
            attachments,
            files);

        await editor.Attachments.Single().SaveAsCommand.ExecuteAsync(null);

        Assert.Equal(bytes, await File.ReadAllBytesAsync(destination));
        Assert.Contains(stored.Id, attachments.OpenCalls);
        Assert.Null(editor.ValidationMessage);
    }

    [Fact]
    public async Task SaveAttachmentAs_WhenADatabaseAppearsAtTheDestinationDuringTheCopy_IsRejected()
    {
        NodeDetails existing = await Db.GetNodeAsync(ReservedContainers.MainId);
        ItemAttachmentView stored = new(
            Guid.NewGuid(),
            existing.Id,
            "race.pdf",
            null,
            2,
            ItemContentRules.ComputeSha256([1, 2]),
            Clock.GetUtcNow());
        string destination = Path.Combine(Db.Directory, "appeared.db");
        FakeItemAttachmentService attachments = new();
        attachments.Stored.Add(stored);
        attachments.Contents[stored.Id] = [1, 2];

        // The first guard runs before the copy; the file appears while the bytes
        // are being written, so only the re-check right before the move sees it.
        attachments.OnOpenRead = () => File.WriteAllText(destination, "not really a database");

        FakeFilePickerService files = new() { AttachmentSavePath = destination };
        ItemEditorViewModel editor = await CreateEditorAsync(
            NewAttachmentNodeDetails(existing.Id, stored),
            attachments,
            files);

        await editor.Attachments.Single().SaveAsCommand.ExecuteAsync(null);

        Assert.Contains("database file", editor.ValidationMessage);
        Assert.Equal("not really a database", await File.ReadAllTextAsync(destination));
        Assert.Empty(Directory.GetFiles(Db.Directory, "appeared.db.tmp-*"));
    }

    [Fact]
    public async Task SaveAttachmentAs_WhenTheDestinationIsAKnownDatabase_IsRejected()
    {
        NodeDetails existing = await Db.GetNodeAsync(ReservedContainers.MainId);
        ItemAttachmentView stored = new(
            Guid.NewGuid(),
            existing.Id,
            "manual.pdf",
            null,
            2,
            ItemContentRules.ComputeSha256([1, 2]),
            Clock.GetUtcNow());
        FakeItemAttachmentService attachments = new();
        attachments.Stored.Add(stored);
        attachments.Contents[stored.Id] = [1, 2];

        // A recent database is protected even when it is not the active one. The
        // file does not have to exist: the canonical paths are compared.
        string recentDatabase = Path.Combine(Db.Directory, "recent", "other.db");
        FakeFilePickerService files = new() { AttachmentSavePath = recentDatabase };
        ItemEditorViewModel editor = await CreateEditorAsync(
            NewAttachmentNodeDetails(existing.Id, stored),
            attachments,
            files,
            [recentDatabase]);

        await editor.Attachments.Single().SaveAsCommand.ExecuteAsync(null);

        Assert.Contains("inventory database", editor.ValidationMessage);
        Assert.False(File.Exists(recentDatabase));
        Assert.Empty(attachments.OpenCalls);
    }

    [Fact]
    public async Task SaveAttachmentAs_WhenThePickerIsCancelled_DoesNothing()
    {
        NodeDetails existing = await Db.GetNodeAsync(ReservedContainers.MainId);
        ItemAttachmentView stored = new(
            Guid.NewGuid(),
            existing.Id,
            "manual.pdf",
            null,
            1,
            ItemContentRules.ComputeSha256([1]),
            Clock.GetUtcNow());
        FakeItemAttachmentService attachments = new();
        attachments.Stored.Add(stored);
        attachments.Contents[stored.Id] = [1];
        ItemEditorViewModel editor = await CreateEditorAsync(
            NewAttachmentNodeDetails(existing.Id, stored),
            attachments,
            new FakeFilePickerService());

        await editor.Attachments.Single().SaveAsCommand.ExecuteAsync(null);

        Assert.Empty(attachments.OpenCalls);
        Assert.Null(editor.ValidationMessage);
    }

    [Fact]
    public async Task DetailsPane_ShowsSelectedItemContent_AndHidesItForFood()
    {
        Guid containerId = await Db.AddContainerAsync("Details box", ReservedContainers.UnallocatedId);
        Guid noteId = await CreateNoteAsync(containerId, "Details notes");
        Guid listId = await CreateListAsync(containerId);
        ItemAttachmentView attachment = await Db.Attachments.AddAsync(
            containerId, "details.txt", null, new MemoryStream(new byte[1024]));
        Guid foodId = await Db.AddItemAsync("Details beans", containerId);

        await App.InitializeAsync();
        InventoryNodeViewModel unallocated = App.FindNode(ReservedContainers.UnallocatedId)!;
        await TestApp.ExpandAsync(unallocated);
        InventoryNodeViewModel detailsBox = App.FindNode(containerId)!;
        await TestApp.ExpandAsync(detailsBox);

        await App.SelectAsync(noteId, "Notes");
        Assert.Equal("Details notes", App.ViewModel.SelectedNotes);
        Assert.True(App.ViewModel.HasSelectedNotes);
        Assert.False(App.ViewModel.HasSelectedListItems);
        Assert.False(App.ViewModel.HasSelectedAttachments);

        await App.SelectAsync(listId, "Checklist");
        Assert.Null(App.ViewModel.SelectedNotes);
        Assert.True(App.ViewModel.HasSelectedListItems);
        Assert.Equal(
            ["First", "Second"],
            App.ViewModel.SelectedListItems.Select(item => item.Text).ToArray());
        Assert.Equal([false, true], App.ViewModel.SelectedListItems.Select(item => item.IsChecked).ToArray());
        Assert.Equal(["\u2610", "\u2611"], App.ViewModel.SelectedListItems.Select(item => item.Glyph).ToArray());

        await App.SelectAsync(attachment.Id, "details.txt");
        Assert.True(App.ViewModel.HasSelectedAttachments);
        AttachmentDisplayViewModel displayed = Assert.Single(App.ViewModel.SelectedAttachments);
        Assert.Equal("details.txt", displayed.FileName);
        Assert.Equal("1 KiB", displayed.SizeText);

        await App.SelectAsync(foodId, "Details beans");
        Assert.Null(App.ViewModel.SelectedNotes);
        Assert.False(App.ViewModel.HasSelectedNotes);
        Assert.False(App.ViewModel.HasSelectedListItems);
        Assert.Empty(App.ViewModel.SelectedListItems);
        Assert.False(App.ViewModel.HasSelectedAttachments);
        Assert.Empty(App.ViewModel.SelectedAttachments);
    }

    [Fact]
    public void TreeNodes_HideInventoryDetailsForContentKinds()
    {
        NodeSummary note = new(
            Guid.NewGuid(),
            NodeKind.Item,
            "Notes",
            BuiltInTypes.NoteItemTypeId,
            "Note",
            ChildCount: 0,
            IsSystem: false,
            Quantity: 1,
            ItemKind: ItemKind.Note);
        NodeSummary food = new(
            Guid.NewGuid(),
            NodeKind.Item,
            "Beans",
            TestInventory.CannedFoodTypeId,
            "Canned Food",
            ChildCount: 0,
            IsSystem: false,
            Quantity: 2,
            ItemKind: ItemKind.Food);

        InventoryNodeViewModel noteNode = new(Db.Tree, note, _ => { });
        InventoryNodeViewModel foodNode = new(Db.Tree, food, _ => { });

        Assert.True(noteNode.IsContentItem);
        Assert.Equal(string.Empty, noteNode.DetailText);
        Assert.False(noteNode.HasDetail);

        Assert.False(foodNode.IsContentItem);
        Assert.Contains("×2", foodNode.DetailText);
    }

    private async Task<ItemEditorViewModel> CreateEditorAsync(
        NodeDetails existing,
        IItemAttachmentService? attachments = null,
        FakeFilePickerService? files = null,
        IReadOnlyList<string>? knownDatabasePaths = null,
        ITreeQueryService? tree = null) =>
        new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            ParentOptionFactory.Build(await Db.Tree.GetContainerChoicesAsync()),
            existing,
            existing.ParentContainerId ?? ReservedContainers.UnallocatedId,
            attachments ?? new FakeItemAttachmentService(),
            files ?? new FakeFilePickerService(),
            Db.DatabasePath,
            knownDatabasePaths,
            tree: tree);

    private async Task<ItemEditorViewModel> CreateNewEditorAsync(
        ItemKind kind,
        FakeItemAttachmentService? attachments = null,
        FakeFilePickerService? files = null)
    {
        ItemEditorViewModel editor = new(
            Db.Inventory,
            new FakeConfirmationService(),
            new FakeDatabaseChangeMonitor(),
            await Db.Types.GetItemTypesAsync(),
            ParentOptionFactory.Build(await Db.Tree.GetContainerChoicesAsync()),
            existing: null,
            ReservedContainers.UnallocatedId,
            attachments ?? new FakeItemAttachmentService(),
            files ?? new FakeFilePickerService(),
            Db.DatabasePath);

        editor.SelectedKind = ItemKindChoice.For(kind);
        return editor;
    }

    private static NodeDetails NewAttachmentNodeDetails(Guid parentId, ItemAttachmentView attachment) =>
        new(
            attachment.Id,
            NodeKind.Item,
            attachment.FileName,
            BuiltInTypes.AttachmentItemTypeId,
            "Attachment",
            parentId,
            IsSystem: false,
            ChildCount: 0,
            Quantity: 1,
            ExpiryDate: null,
            MaintenanceDate: null,
            DateTimeOffset.UnixEpoch,
            DateTimeOffset.UnixEpoch,
            [],
            ItemKind: ItemKind.Attachment,
            Attachment: attachment);

    private Task<Guid> CreateNoteAsync(Guid containerId, string noteText) =>
        Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Notes",
            BuiltInTypes.NoteItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: noteText));

    private Task<Guid> CreateListAsync(Guid containerId) =>
        Db.Inventory.CreateItemAsync(new CreateItemRequest(
            "Checklist",
            BuiltInTypes.ListItemTypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries:
            [
                new ItemListEntryInput(null, "First", false),
                new ItemListEntryInput(null, "Second", true),
            ]));

    [Fact]
    public async Task Save_ExistingAttachmentItem_WithAReplacement_PreservesContentTypeAndFieldValues()
    {
        Guid fieldId = await AddStringFieldToAttachmentTypeAsync("Source");
        byte[] original = [1, 2, 3];
        byte[] replacement = [9, 8, 7, 6];
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.UnallocatedId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.pdf", "application/pdf", new MemoryStream(original));

        FakeItemAttachmentService attachments = new();
        attachments.Stored.Add(added);
        attachments.Contents[added.Id] = original;
        FakeFilePickerService files = new()
        {
            AttachmentPath = WriteTempFile("replacement.txt", replacement),
        };
        ItemEditorViewModel editor = await CreateEditorAsync(
            NewAttachmentNodeDetails(containerId, added),
            attachments,
            files);

        editor.FieldRows.Single(row => row.FieldDefinitionId == fieldId).TextValue = "Warehouse";
        await editor.ChooseAttachmentFileCommand.ExecuteAsync(null);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.ValidationMessage);
        FakeItemAttachmentService.ReplaceCall call = Assert.Single(attachments.Replaces);
        Assert.Equal("application/pdf", call.ContentType);
        Assert.Equal(containerId, call.NewContainerId);

        FieldValueInput value = Assert.Single(call.FieldValues!);
        Assert.Equal("Warehouse", value.TextValue);
    }

    [Fact]
    public async Task Save_ExistingAttachmentItem_WithAReplacement_MovesInTheSameServiceCall()
    {
        Guid from = await Db.AddContainerAsync("From box", ReservedContainers.UnallocatedId);
        Guid to = await Db.AddContainerAsync("To box", ReservedContainers.UnallocatedId);
        byte[] original = [1, 2, 3];
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            from, "original.txt", null, new MemoryStream(original));

        FakeItemAttachmentService attachments = new();
        attachments.Stored.Add(added);
        attachments.Contents[added.Id] = original;
        FakeFilePickerService files = new()
        {
            AttachmentPath = WriteTempFile("replacement.txt", [9, 8, 7]),
        };
        ItemEditorViewModel editor = await CreateEditorAsync(
            NewAttachmentNodeDetails(from, added),
            attachments,
            files);

        editor.SelectedParent = editor.ParentOptions.Single(option => option.Id == to);
        await editor.ChooseAttachmentFileCommand.ExecuteAsync(null);
        await editor.SaveCommand.ExecuteAsync(null);

        // One service call carries the replacement and the move, so a failed move
        // cannot leave the bytes committed.
        FakeItemAttachmentService.ReplaceCall call = Assert.Single(attachments.Replaces);
        Assert.Equal(to, call.NewContainerId);
        Assert.Null(editor.ValidationMessage);
    }

    [Fact]
    public async Task Save_ExistingAttachmentItem_WithoutANewFile_PersistsTheRenameAndFields()
    {
        Guid fieldId = await AddStringFieldToAttachmentTypeAsync("Source");
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.UnallocatedId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.txt", "text/plain", new MemoryStream([1, 2, 3]));

        ItemEditorViewModel editor = await CreateEditorAsync(await Db.GetNodeAsync(added.Id));

        editor.Name = "Renamed attachment";
        editor.FieldRows.Single(row => row.FieldDefinitionId == fieldId).TextValue = "Shelf";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(editor.ValidationMessage);
        NodeDetails reopened = await Db.GetNodeAsync(added.Id);
        Assert.Equal("Renamed attachment", reopened.Name);
        Assert.Equal("Shelf", Assert.Single(reopened.FieldValues).TextValue);
    }

    [Fact]
    public async Task Save_ExistingNoteItem_OnConflictWithTree_RebasesAndOverwritesOnRetry()
    {
        Guid containerId = await Db.AddContainerAsync("Notes box", ReservedContainers.UnallocatedId);
        Guid noteId = await CreateNoteAsync(containerId, "Original");
        NodeDetails details = await Db.GetNodeAsync(noteId);
        ItemEditorViewModel editor = await CreateEditorAsync(details, tree: Db.Tree);
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            noteId,
            details.Name,
            details.TypeId,
            containerId,
            1,
            null,
            null,
            [],
            NoteText: "Concurrent notes"));

        editor.Name = "My Note Title";
        editor.Notes = "My edited notes";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(closed);
        Assert.Null(editor.Result);
        Assert.False(editor.IsSaving);
        Assert.Equal("My Note Title", editor.Name);
        Assert.Equal("My edited notes", editor.Notes);
        Assert.Contains("Your edits are still here; saving again will overwrite the newer version.", editor.ValidationMessage);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.NotNull(editor.Result);
        NodeDetails saved = await Db.GetNodeAsync(noteId);
        Assert.Equal("My Note Title", saved.Name);
        Assert.Equal("My edited notes", saved.NoteText);
    }

    [Fact]
    public async Task Save_ExistingListItem_OnConflictWithTree_RebasesAndOverwritesOnRetry()
    {
        Guid containerId = await Db.AddContainerAsync("List box", ReservedContainers.UnallocatedId);
        Guid listId = await CreateListAsync(containerId);
        NodeDetails details = await Db.GetNodeAsync(listId);
        ItemEditorViewModel editor = await CreateEditorAsync(details, tree: Db.Tree);
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            listId,
            details.Name,
            details.TypeId,
            containerId,
            1,
            null,
            null,
            [],
            ListEntries: [new ItemListEntryInput(null, "Concurrent entry", false)]));

        editor.Name = "Updated Checklist";
        editor.ListItems[0].IsChecked = true;
        editor.NewListItemText = "Third";
        editor.AddListItemCommand.Execute(null);
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(closed);
        Assert.Null(editor.Result);
        Assert.Equal("Updated Checklist", editor.Name);
        Assert.Equal(["First", "Second", "Third"], editor.ListItems.Select(row => row.Text).ToArray());
        Assert.True(editor.ListItems[0].IsChecked);
        Assert.Contains("Your edits are still here; saving again will overwrite the newer version.", editor.ValidationMessage);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.NotNull(editor.Result);
        NodeDetails saved = await Db.GetNodeAsync(listId);
        Assert.Equal("Updated Checklist", saved.Name);
        Assert.Equal(["First", "Second", "Third"], saved.ListEntries!.Select(item => item.Text).ToArray());
        Assert.Equal([true, true, false], saved.ListEntries!.Select(item => item.IsChecked).ToArray());
    }

    [Fact]
    public async Task Save_ExistingAttachmentMetadata_OnConflictWithTree_RebasesAndOverwritesOnRetry()
    {
        Guid fieldId = await AddStringFieldToAttachmentTypeAsync("Source");
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.UnallocatedId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.txt", "text/plain", new MemoryStream([1, 2, 3]));
        ItemEditorViewModel editor = await CreateEditorAsync(
            await Db.GetNodeAsync(added.Id),
            attachments: Db.Attachments,
            tree: Db.Tree);
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            added.Id,
            "Concurrent name",
            BuiltInTypes.AttachmentItemTypeId,
            containerId,
            1,
            null,
            null,
            [new FieldValueInput(fieldId, null, "Drawer")]));

        editor.Name = "My attachment name";
        editor.FieldRows.Single(row => row.FieldDefinitionId == fieldId).TextValue = "Shelf";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(closed);
        Assert.Null(editor.Result);
        Assert.Equal("My attachment name", editor.Name);
        Assert.Equal("Shelf", editor.FieldRows.Single(row => row.FieldDefinitionId == fieldId).TextValue);
        Assert.Contains("Your edits are still here; saving again will overwrite the newer version.", editor.ValidationMessage);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.NotNull(editor.Result);
        NodeDetails saved = await Db.GetNodeAsync(added.Id);
        Assert.Equal("My attachment name", saved.Name);
        Assert.Equal("Shelf", Assert.Single(saved.FieldValues).TextValue);
    }

    [Fact]
    public async Task Save_ExistingAttachmentReplacement_OnConflictWithRealServiceAndTree_RebasesAndOverwritesOnRetry()
    {
        Guid fieldId = await AddStringFieldToAttachmentTypeAsync("Source");
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.UnallocatedId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.txt", "text/plain", new MemoryStream([1, 2, 3]));

        byte[] replacementBytes = [9, 8, 7, 6, 5];
        FakeFilePickerService files = new()
        {
            AttachmentPath = WriteTempFile("replacement.bin", replacementBytes),
        };
        ItemEditorViewModel editor = await CreateEditorAsync(
            await Db.GetNodeAsync(added.Id),
            attachments: Db.Attachments,
            files: files,
            tree: Db.Tree);
        bool? closed = null;
        editor.CloseRequested += saved => closed = saved;

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            added.Id,
            "Concurrent attachment name",
            BuiltInTypes.AttachmentItemTypeId,
            containerId,
            1,
            null,
            null,
            []));

        await editor.ChooseAttachmentFileCommand.ExecuteAsync(null);
        editor.Name = "Replaced manual";
        editor.FieldRows.Single(row => row.FieldDefinitionId == fieldId).TextValue = "Cabinet";
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.Null(closed);
        Assert.Null(editor.Result);
        Assert.False(editor.IsSaving);
        Assert.Equal("Replaced manual", editor.Name);
        Assert.Equal("replacement.bin", editor.PendingAttachmentFileName);
        Assert.Equal("Cabinet", editor.FieldRows.Single(row => row.FieldDefinitionId == fieldId).TextValue);
        Assert.Contains("Your edits are still here; saving again will overwrite the newer version.", editor.ValidationMessage);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await editor.SaveCommand.ExecuteAsync(null);

        Assert.True(closed);
        Assert.NotNull(editor.Result);
        NodeDetails saved = await Db.GetNodeAsync(added.Id);
        Assert.Equal("Replaced manual", saved.Name);
        Assert.Equal("replacement.bin", saved.Attachment!.FileName);
        Assert.Equal("Cabinet", Assert.Single(saved.FieldValues).TextValue);

        using ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(added.Id);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        Assert.Equal(replacementBytes, buffer.ToArray());
    }

    private async Task<Guid> AddStringFieldToAttachmentTypeAsync(string name)
    {
        ItemTypeDetails attachmentType = (await Db.Types.GetItemTypesAsync())
            .Single(type => type.Id == BuiltInTypes.AttachmentItemTypeId);

        await Db.Types.SaveItemTypeAsync(new SaveItemTypeRequest(
            attachmentType.Id,
            attachmentType.Name,
            attachmentType.Kind,
            [
                new FieldDefinitionRequest(
                    null,
                    name,
                    FieldType.String,
                    IsRequired: false,
                    DisplayOrder: attachmentType.Fields.Count,
                    HelpText: null),
            ]));

        ItemTypeDetails saved = (await Db.Types.GetItemTypesAsync())
            .Single(type => type.Id == BuiltInTypes.AttachmentItemTypeId);
        return Assert.Single(saved.Fields, field => field.Name == name).Id;
    }

    private string WriteTempFile(string name, byte[] bytes)
    {
        string path = Path.Combine(Db.Directory, name);
        File.WriteAllBytes(path, bytes);
        return path;
    }
}
