using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Data;
using InventoryManager.Data.Services;
using InventoryManager.Tests.Support;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// Container attachments through the real service and a real SQLite file:
/// storing bytes, metadata, hashes, the size/count budgets, file-name
/// normalisation, the container timestamp bump, and read-only behaviour.
/// </summary>
public sealed class ItemAttachmentTests : DatabaseTest
{
    [Fact]
    public async Task AddAsync_StoresTheBytesLengthHashAndMetadata()
    {
        Guid containerId = await Db.AddContainerAsync("Attachment box", ReservedContainers.MainId);
        byte[] bytes = BuildBytes(1500);
        DateTimeOffset createdAt = Db.Clock.GetUtcNow();

        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId,
            "inventory-list.txt",
            contentType: null,
            new MemoryStream(bytes));

        Assert.Equal(containerId, added.ContainerId);
        Assert.Equal("inventory-list.txt", added.FileName);
        Assert.Equal("text/plain", added.ContentType);
        Assert.Equal(bytes.LongLength, added.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(bytes), added.Sha256);
        Assert.Matches("^[0-9a-f]{64}$", added.Sha256);
        Assert.Equal(createdAt, added.CreatedAt);

        ItemAttachmentView listed = Assert.Single(await Db.Attachments.ListAsync(containerId));
        Assert.Equal(added, listed);
        Assert.Equal(added, await Db.Attachments.GetAsync(added.Id));

        using ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(added.Id);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);

        Assert.Equal(added, content.Attachment);
        Assert.Equal(bytes, buffer.ToArray());
    }

    [Fact]
    public void ItemAttachmentView_ExposesMetadataOnly()
    {
        Assert.DoesNotContain(
            typeof(ItemAttachmentView).GetProperties(),
            property => property.PropertyType == typeof(byte[]));
        Assert.Null(typeof(ItemAttachmentView).GetProperty("Content"));
    }

    [Fact]
    public async Task AddAsync_WithAnEmptyFile_IsRejectedAndStoresNothing()
    {
        Guid containerId = await Db.AddContainerAsync("Empty file box", ReservedContainers.MainId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(containerId, "empty.txt", null, new MemoryStream([])));

        Assert.Contains("must not be empty", exception.Message);
        Assert.Empty(await Db.Attachments.ListAsync(containerId));
    }

    [Fact]
    public async Task AddAsync_WithAFileOverThePerFileLimit_IsRejectedAndStoresNothing()
    {
        Guid containerId = await Db.AddContainerAsync("Large file box", ReservedContainers.MainId);
        byte[] bytes = new byte[(int)ItemContentRules.MaxAttachmentBytes + 1];

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(containerId, "big.bin", null, new MemoryStream(bytes)));

        Assert.Contains(ItemContentRules.FormatBytes(ItemContentRules.MaxAttachmentBytes), exception.Message);
        Assert.Empty(await Db.Attachments.ListAsync(containerId));
    }

    [Fact]
    public async Task AddAsync_WhenTheContainerAlreadyHoldsItsByteBudget_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Full container", ReservedContainers.MainId);

        for (int index = 0; index < 10; index++)
        {
            await SeedStoredAttachmentAsync(containerId, ItemContentRules.MaxAttachmentBytes);
        }

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(containerId, "one-more.bin", null, new MemoryStream([1])));

        Assert.Contains("A container can hold at most", exception.Message);
    }

    [Fact]
    public async Task AddAsync_WhenTheDatabaseAlreadyHoldsItsByteBudget_IsRejected()
    {
        Guid first = await Db.AddContainerAsync("First", ReservedContainers.MainId);
        Guid second = await Db.AddContainerAsync("Second", ReservedContainers.MainId);
        Guid third = await Db.AddContainerAsync("Third", ReservedContainers.MainId);
        Guid target = await Db.AddContainerAsync("Target", ReservedContainers.MainId);

        for (int index = 0; index < 9; index++)
        {
            await SeedStoredAttachmentAsync(first, ItemContentRules.MaxAttachmentBytes);
            await SeedStoredAttachmentAsync(second, ItemContentRules.MaxAttachmentBytes);
        }

        for (int index = 0; index < 8; index++)
        {
            await SeedStoredAttachmentAsync(third, ItemContentRules.MaxAttachmentBytes);
        }

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(target, "one-more.bin", null, new MemoryStream([1])));

        Assert.Contains("The database can hold at most", exception.Message);
    }

    [Fact]
    public async Task AddAsync_WhenTheContainerAlreadyHasFiftyAttachments_IsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Busy container", ReservedContainers.MainId);

        for (int index = 0; index < ItemContentRules.MaxAttachmentsPerContainer; index++)
        {
            await SeedStoredAttachmentAsync(containerId, length: 1);
        }

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(containerId, "one-more.bin", null, new MemoryStream([1])));

        Assert.Contains(
            $"at most {ItemContentRules.MaxAttachmentsPerContainer} attachments",
            exception.Message);
    }

    [Theory]
    [InlineData(@"C:\Users\me\Reports\Réserve 2024.txt", "Réserve 2024.txt")]
    [InlineData("folder/sub/file.txt", "file.txt")]
    [InlineData("bad\u0001name\u0002.txt", "badname.txt")]
    [InlineData("../file.txt", "file.txt")]
    [InlineData(@"..\file.txt", "file.txt")]
    [InlineData("bad\0name.txt", "badname.txt")]
    [InlineData("\u202Eevil.txt", "evil.txt")]
    [InlineData("   ", "attachment")]
    [InlineData("folder/", "attachment")]
    public async Task AddAsync_NormalisesTheFileNameToADisplayLabel(string supplied, string expected)
    {
        Guid containerId = await Db.AddContainerAsync("Name box", ReservedContainers.MainId);

        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId,
            supplied,
            contentType: null,
            new MemoryStream([1, 2, 3]));

        Assert.Equal(expected, added.FileName);
        Assert.Equal(expected, Assert.Single(await Db.Attachments.ListAsync(containerId)).FileName);
    }

    [Fact]
    public async Task AddAsync_WithAnOverlongFileName_TruncatesItToTheColumnLimit()
    {
        Guid containerId = await Db.AddContainerAsync("Long name box", ReservedContainers.MainId);
        string supplied = new string('a', ItemContentRules.MaxAttachmentFileNameLength + 40) + ".txt";

        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId,
            supplied,
            contentType: null,
            new MemoryStream([1]));

        Assert.Equal(ItemContentRules.MaxAttachmentFileNameLength, added.FileName.Length);
    }

    [Fact]
    public async Task AddAsync_WithAnExplicitContentType_TrimsAndKeepsIt()
    {
        Guid containerId = await Db.AddContainerAsync("Type box", ReservedContainers.MainId);

        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId,
            "notes.txt",
            "  text/custom  ",
            new MemoryStream([1]));

        Assert.Equal("text/custom", added.ContentType);
    }

    [Fact]
    public async Task AddAsync_WithAnUnknownContainer_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(Guid.NewGuid(), "file.txt", null, new MemoryStream([1])));

        Assert.Contains("container was not found", exception.Message);
    }

    [Fact]
    public async Task AddAsync_OnRoot_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(ReservedContainers.RootId, "file.txt", null, new MemoryStream([1])));

        Assert.Contains("Root cannot hold attachments", exception.Message);
    }

    [Fact]
    public async Task ListAsync_WithAnUnknownContainer_IsRejected()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ListAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task ListAsync_ReturnsAttachmentsInTheOrderTheyWereAdded()
    {
        Guid containerId = await Db.AddContainerAsync("Order box", ReservedContainers.MainId);

        ItemAttachmentView first = await Db.Attachments.AddAsync(
            containerId, "first.txt", null, new MemoryStream([1]));
        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        ItemAttachmentView second = await Db.Attachments.AddAsync(
            containerId, "second.txt", null, new MemoryStream([2]));

        Assert.Equal(
            [first.Id, second.Id],
            (await Db.Attachments.ListAsync(containerId)).Select(attachment => attachment.Id).ToArray());
    }

    [Fact]
    public async Task GetAsync_ForAnUnknownAttachment_ReturnsNull()
    {
        Assert.Null(await Db.Attachments.GetAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task OpenReadAsync_ForAnUnknownAttachment_IsRejected()
    {
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.OpenReadAsync(Guid.NewGuid()));

        Assert.Contains("attachment was not found", exception.Message);
    }

    [Fact]
    public async Task DeleteAsync_RemovesTheRow_ThenGetReturnsNullAndOpenReadIsRejected()
    {
        Guid containerId = await Db.AddContainerAsync("Delete box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "gone.txt", null, new MemoryStream(BuildBytes(300)));

        await Db.Attachments.DeleteAsync(added.Id);

        Assert.Null(await Db.Attachments.GetAsync(added.Id));
        Assert.Empty(await Db.Attachments.ListAsync(containerId));
        await Assert.ThrowsAsync<InventoryRuleException>(() => Db.Attachments.OpenReadAsync(added.Id));
    }

    [Fact]
    public async Task DeleteAsync_WithAnUnknownAttachment_IsRejected()
    {
        await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.DeleteAsync(Guid.NewGuid()));
    }

    [Fact]
    public async Task AddAndDelete_BumpTheContainersUpdatedAt()
    {
        Guid containerId = await Db.AddContainerAsync("Timestamp box", ReservedContainers.MainId);
        DateTimeOffset initial = (await Db.GetNodeAsync(containerId)).UpdatedAt;
        Db.Clock.Advance(TimeSpan.FromMinutes(5));

        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "stamp.txt", null, new MemoryStream([1]));

        Assert.Equal(Db.Clock.GetUtcNow(), (await Db.GetNodeAsync(containerId)).UpdatedAt);
        Assert.NotEqual(initial, (await Db.GetNodeAsync(containerId)).UpdatedAt);

        Db.Clock.Advance(TimeSpan.FromMinutes(5));
        await Db.Attachments.DeleteAsync(added.Id);

        Assert.Equal(Db.Clock.GetUtcNow(), (await Db.GetNodeAsync(containerId)).UpdatedAt);
    }

    [Fact]
    public async Task ReadOnlyDatabase_ServesReadsButRefusesAttachmentWrites()
    {
        Guid containerId = await Db.AddContainerAsync("Read only box", ReservedContainers.MainId);
        byte[] bytes = BuildBytes(700);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "keep.txt", null, new MemoryStream(bytes));

        await Db.Workspace.CloseAsync();
        SqliteTestPools.ClearPool(Db.DatabasePath);
        await Db.Workspace.OpenAsync(Db.DatabasePath, readOnly: true);

        ItemAttachmentView listed = Assert.Single(await Db.Attachments.ListAsync(containerId));
        Assert.Equal(added.Id, listed.Id);

        using (ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(added.Id))
        using (MemoryStream buffer = new())
        {
            await content.Content.CopyToAsync(buffer);
            Assert.Equal(bytes, buffer.ToArray());
        }

        DbUpdateException addException = await Assert.ThrowsAsync<DbUpdateException>(
            () => Db.Attachments.AddAsync(containerId, "blocked.txt", null, new MemoryStream([1])));
        SqliteException addSqlite = Assert.IsType<SqliteException>(addException.InnerException);
        Assert.Equal(8, addSqlite.SqliteErrorCode);

        SqliteException deleteException = await Assert.ThrowsAsync<SqliteException>(
            () => Db.Attachments.DeleteAsync(added.Id));
        Assert.Equal(8, deleteException.SqliteErrorCode);

        Assert.Equal(added.Id, Assert.Single(await Db.Attachments.ListAsync(containerId)).Id);
    }

    [Theory]
    [InlineData("report:2024*.txt", "report2024.txt")]
    [InlineData("..", "attachment")]
    [InlineData("CON", "attachment")]
    [InlineData("con.txt", "attachment")]
    [InlineData("NUL.tar.gz", "attachment")]
    [InlineData("folder/sub/file.txt", "file.txt")]
    [InlineData("..\\..\\evil.txt", "evil.txt")]
    [InlineData("bad\0name.txt", "badname.txt")]
    [InlineData("re\u202Eport.txt", "report.txt")]
    public void NormalizeAttachmentFileName_ProducesAPlatformIndependentLabel(
        string supplied,
        string expected) =>
        Assert.Equal(expected, ItemContentRules.NormalizeAttachmentFileName(supplied));

    [Fact]
    public void NormalizeAttachmentFileName_KeepsAZeroWidthJoinerInAnEmojiSequence()
    {
        // The family emoji is four code points joined by U+200D. It is a format
        // character, but stripping it would change the glyph to separate people.
        const string Family = "\U0001F468\u200D\U0001F469\u200D\U0001F467.png";

        Assert.Equal(Family, ItemContentRules.NormalizeAttachmentFileName(Family));
    }

    [Fact]
    public void NormalizeAttachmentFileName_TruncatesAtACodePointBoundaryAndKeepsTheExtension()
    {
        string supplied = new string('a', 250) + "😀" + ".txt";

        string normalized = ItemContentRules.NormalizeAttachmentFileName(supplied);

        Assert.True(normalized.Length <= ItemContentRules.MaxAttachmentFileNameLength);
        Assert.EndsWith(".txt", normalized, StringComparison.Ordinal);
        Assert.DoesNotContain(normalized, char.IsSurrogate);
    }

    [Fact]
    public void NormalizeContentType_RejectsControlCharacters()
    {
        InventoryRuleException exception = Assert.Throws<InventoryRuleException>(
            () => ItemContentRules.NormalizeContentType("text/plain\r\nX"));

        Assert.Contains("control characters", exception.Message);
    }

    [Theory]
    [InlineData("evil\u0007name.txt", "evil name.txt")]
    [InlineData("evil\u001B[31m.txt", "evil [31m.txt")]
    [InlineData("re\u202Eport.txt", "re port.txt")]
    [InlineData("", "(unnamed)")]
    public void FormatForMessage_RemovesControlAndFormatCharacters(
        string supplied,
        string expected) =>
        Assert.Equal(expected, ItemContentRules.FormatForMessage(supplied));

    [Fact]
    public void FormatForMessage_TruncatesALongName()
    {
        string supplied = new string('a', ItemContentRules.MaxAttachmentFileNameLength);

        string formatted = ItemContentRules.FormatForMessage(supplied);

        Assert.Equal(
            new string('a', ItemContentRules.MaxFileNameInMessageLength) + "...",
            formatted);
    }

    [Fact]
    public async Task TheDatabaseRejectsAZeroLengthAttachmentRow()
    {
        Guid containerId = await Db.AddContainerAsync("Zero row box", ReservedContainers.MainId);
        await using InventoryDbContext context = await Db.CreateContextAsync();

        Item zeroItem = new()
        {
            Id = Guid.NewGuid(),
            Name = "zero.bin",
            ItemTypeId = BuiltInTypes.AttachmentItemTypeId,
            ContainerId = containerId,
            Quantity = 1,
            CreatedAt = Db.Clock.GetUtcNow(),
            UpdatedAt = Db.Clock.GetUtcNow(),
        };

        context.Items.Add(zeroItem);

        context.ItemAttachments.Add(new ItemAttachment
        {
            ItemId = zeroItem.Id,
            FileName = "zero.bin",
            ContentType = null,
            Length = 0,
            Sha256 = ItemContentRules.ComputeSha256([1]),
            Content = [1],
            CreatedAt = Db.Clock.GetUtcNow(),
        });

        DbUpdateException exception = await Assert.ThrowsAsync<DbUpdateException>(
            () => context.SaveChangesAsync());

        Assert.Contains(
            "CK_ItemAttachments_Length",
            exception.InnerException?.Message ?? string.Empty,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task DuplicateContainer_WhenTheDatabaseAttachmentBudgetIsFull_IsRejectedBeforeCopying()
    {
        Guid source = await Db.AddContainerAsync("Copy source", ReservedContainers.MainId);
        await Db.Attachments.AddAsync(source, "one.txt", null, new MemoryStream([1]));

        Guid first = await Db.AddContainerAsync("Budget one", ReservedContainers.MainId);
        Guid second = await Db.AddContainerAsync("Budget two", ReservedContainers.MainId);
        Guid third = await Db.AddContainerAsync("Budget three", ReservedContainers.MainId);

        for (int index = 0; index < 9; index++)
        {
            await SeedStoredAttachmentAsync(first, ItemContentRules.MaxAttachmentBytes);
            await SeedStoredAttachmentAsync(second, ItemContentRules.MaxAttachmentBytes);
        }

        for (int index = 0; index < 8; index++)
        {
            await SeedStoredAttachmentAsync(third, ItemContentRules.MaxAttachmentBytes);
        }

        int containersBefore = await Db.CountContainersAsync();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Inventory.DuplicateContainerAsync(source));

        Assert.Contains("attachment limit", exception.Message);
        Assert.Equal(containersBefore, await Db.CountContainersAsync());
        Assert.Single(await Db.Attachments.ListAsync(source));
    }

    [Fact]
    public async Task AddAsync_ToAnUnknownContainer_DoesNotReadTheUploadStream()
    {
        ThrowingReadStream stream = new();

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.AddAsync(Guid.NewGuid(), "file.txt", null, stream));

        Assert.Contains("container was not found", exception.Message);
        Assert.False(stream.WasRead);
    }

    [Fact]
    public async Task GetNode_SelectsAttachmentMetadataWithoutTheContentColumn()
    {
        Guid containerId = await Db.AddContainerAsync("Metadata box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "metadata.txt", null, new MemoryStream([1, 2]));

        List<string> commands = [];
        DbContextOptions<InventoryDbContext> options = new DbContextOptionsBuilder<InventoryDbContext>()
            .UseSqlite(new SqliteConnectionStringBuilder
            {
                DataSource = Db.DatabasePath,
                Mode = SqliteOpenMode.ReadWrite,
                Pooling = false,
            }.ToString())
            .LogTo(
                message =>
                {
                    if (message.Contains("SELECT", StringComparison.Ordinal))
                    {
                        commands.Add(message);
                    }
                },
                LogLevel.Information)
            .Options;

        TreeQueryService tree = new(new CapturingContextFactory(options));
        await tree.GetNodeAsync(added.Id);

        string attachmentQuery = Assert.Single(
            commands,
            command => command.Contains("ItemAttachments", StringComparison.Ordinal));
        Assert.DoesNotContain("\"Content\"", attachmentQuery, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReplaceAsync_ReplacesTheBytesNameMetadataAndItemName()
    {
        Guid containerId = await Db.AddContainerAsync("Replace box", ReservedContainers.MainId);
        byte[] original = BuildBytes(64);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.txt", "text/plain", new MemoryStream(original));
        DateTimeOffset initialContainerTimestamp = (await Db.GetNodeAsync(containerId)).UpdatedAt;

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        byte[] replacement = BuildBytes(120, seed: 41);

        ItemAttachmentView replaced = await Db.Attachments.ReplaceAsync(
            added.Id,
            "Renamed attachment",
            "replacement.bin",
            "application/octet-stream",
            new MemoryStream(replacement));

        Assert.Equal(added.Id, replaced.Id);
        Assert.Equal(containerId, replaced.ContainerId);
        Assert.Equal("replacement.bin", replaced.FileName);
        Assert.Equal("application/octet-stream", replaced.ContentType);
        Assert.Equal(replacement.LongLength, replaced.Length);
        Assert.Equal(ItemContentRules.ComputeSha256(replacement), replaced.Sha256);
        Assert.Equal(replaced, await Db.Attachments.GetAsync(added.Id));

        NodeDetails item = await Db.GetNodeAsync(added.Id);
        Assert.Equal(ItemKind.Attachment, item.ItemKind);
        Assert.Equal("Renamed attachment", item.Name);
        Assert.Equal(Db.Clock.GetUtcNow(), (await Db.GetNodeAsync(containerId)).UpdatedAt);
        Assert.NotEqual(initialContainerTimestamp, (await Db.GetNodeAsync(containerId)).UpdatedAt);

        using ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(added.Id);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        Assert.Equal(replacement, buffer.ToArray());
    }

    [Fact]
    public async Task ReplaceAsync_WhenTheReplacementExceedsTheContainerBudget_IsRejectedAndKeepsTheOldBytes()
    {
        Guid containerId = await Db.AddContainerAsync("Replace budget box", ReservedContainers.MainId);
        byte[] original = BuildBytes(4);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "own.bin", null, new MemoryStream(original));

        for (int index = 0; index < 10; index++)
        {
            await SeedStoredAttachmentAsync(containerId, ItemContentRules.MaxAttachmentBytes);
        }

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "own.bin",
                "own.bin",
                null,
                new MemoryStream([2])));

        Assert.Contains("A container can hold at most", exception.Message);

        using ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(added.Id);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        Assert.Equal(original, buffer.ToArray());
        Assert.Equal("own.bin", (await Db.Attachments.GetAsync(added.Id))!.FileName);
    }

    [Fact]
    public async Task ReplaceAsync_WhenTheMoveTargetIsRoot_IsRejectedAndKeepsEverythingCommitted()
    {
        Guid containerId = await Db.AddContainerAsync("Replace move box", ReservedContainers.MainId);
        byte[] original = BuildBytes(32);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.txt", "text/plain", new MemoryStream(original));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "Renamed attachment",
                "replacement.bin",
                "application/octet-stream",
                new MemoryStream(BuildBytes(48, seed: 7)),
                newContainerId: ReservedContainers.RootId));

        Assert.Contains("Root", exception.Message);

        // The failed move must not leave the replacement, rename, or metadata
        // committed: the old two-step save replaced before moving.
        NodeDetails item = await Db.GetNodeAsync(added.Id);
        Assert.Equal("original.txt", item.Name);
        Assert.Equal(containerId, item.ParentContainerId);

        ItemAttachmentView stored = (await Db.Attachments.GetAsync(added.Id))!;
        Assert.Equal("original.txt", stored.FileName);
        Assert.Equal("text/plain", stored.ContentType);
        Assert.Equal(original.LongLength, stored.Length);

        using ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(added.Id);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        Assert.Equal(original, buffer.ToArray());
    }

    [Fact]
    public async Task ReplaceAsync_WhenTheMoveTargetIsFull_RejectsBeforeReadingTheStream()
    {
        Guid sourceContainerId = await Db.AddContainerAsync("Source box", ReservedContainers.MainId);
        Guid targetContainerId = await Db.AddContainerAsync("Full target box", ReservedContainers.MainId);
        byte[] original = BuildBytes(4);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            sourceContainerId, "own.bin", null, new MemoryStream(original));

        for (int index = 0; index < 10; index++)
        {
            await SeedStoredAttachmentAsync(targetContainerId, ItemContentRules.MaxAttachmentBytes);
        }

        ThrowingReadStream stream = new();
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "own.bin",
                "own.bin",
                null,
                stream,
                newContainerId: targetContainerId));

        Assert.Contains("A container can hold at most", exception.Message);
        Assert.False(stream.WasRead);
    }

    [Fact]
    public async Task ReplaceAsync_WhenTheContainerHasExactlyFiftyAttachments_AllowsInPlaceReplacement()
    {
        Guid containerId = await Db.AddContainerAsync("Full count box", ReservedContainers.MainId);

        for (int index = 0; index < ItemContentRules.MaxAttachmentsPerContainer; index++)
        {
            await SeedStoredAttachmentAsync(containerId, length: 1);
        }

        ItemAttachmentView first = (await Db.Attachments.ListAsync(containerId))[0];
        byte[] replacement = BuildBytes(16);

        ItemAttachmentView replaced = await Db.Attachments.ReplaceAsync(
            first.Id,
            "renamed",
            "renamed.bin",
            null,
            new MemoryStream(replacement));

        Assert.Equal(first.Id, replaced.Id);
        Assert.Equal(containerId, replaced.ContainerId);
        Assert.Equal(replacement.LongLength, replaced.Length);
    }

    [Fact]
    public async Task ReplaceAsync_WhenTheExistingAttachmentIsAlreadyInRoot_IsRejectedAndKeepsEverythingCommitted()
    {
        Guid containerId = await Db.AddContainerAsync("Root move box", ReservedContainers.MainId);
        byte[] original = BuildBytes(4);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "root.bin", "application/octet-stream", new MemoryStream(original));

        // Bypass CK_Items_NotInRoot to create the corrupt state. The payload row's
        // ItemId does not change, so the Root exclusion triggers on the content
        // tables do not fire; only the Items row moves to Root.
        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            await context.Database.OpenConnectionAsync();
            await context.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = ON;");
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"UPDATE Items SET ContainerId = {ReservedContainers.RootId} WHERE Id = {added.Id};");
            await context.Database.ExecuteSqlRawAsync("PRAGMA ignore_check_constraints = OFF;");
        }

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "renamed",
                "renamed.bin",
                null,
                new MemoryStream(BuildBytes(8))));

        Assert.Contains("Root", exception.Message);

        NodeDetails item = await Db.GetNodeAsync(added.Id);
        Assert.Equal("root.bin", item.Name);
    }

    [Fact]
    public async Task ReplaceAsync_WithAStaleExpectedUpdatedAt_IsRejectedAndKeepsTheOldBytes()
    {
        Guid containerId = await Db.AddContainerAsync("Concurrency box", ReservedContainers.MainId);
        byte[] original = BuildBytes(48);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "original.txt", null, new MemoryStream(original));
        NodeDetails asRead = await Db.GetNodeAsync(added.Id);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            added.Id,
            "Renamed by the app",
            asRead.TypeId,
            containerId,
            1,
            null,
            null,
            []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "Stale replacement",
                "stale.bin",
                null,
                new MemoryStream(BuildBytes(80, seed: 5)),
                expectedUpdatedAt: asRead.UpdatedAt));

        Assert.Contains("changed since it was read", exception.Message);

        ItemAttachmentView stored = (await Db.Attachments.GetAsync(added.Id))!;
        Assert.Equal("original.txt", stored.FileName);
        Assert.Equal(original.LongLength, stored.Length);
        Assert.Equal(original, await ReadAttachmentBytesAsync(added.Id));
    }

    [Fact]
    public async Task ReplaceAsync_WithFieldValues_ReplacesTheStoredValues()
    {
        Guid fieldId = await AddStringFieldToAttachmentTypeAsync("Source");
        Guid containerId = await Db.AddContainerAsync("Fields box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId,
            "original.txt",
            null,
            new MemoryStream(BuildBytes(20)),
            fieldValues: [TestInventory.Text(fieldId, "Old shelf")]);

        await Db.Attachments.ReplaceAsync(
            added.Id,
            "Renamed",
            "replacement.txt",
            null,
            new MemoryStream(BuildBytes(30, seed: 9)),
            fieldValues: [TestInventory.Text(fieldId, "New shelf")]);

        NodeDetails details = await Db.GetNodeAsync(added.Id);
        FieldValueView value = Assert.Single(details.FieldValues);
        Assert.Equal(fieldId, value.FieldDefinitionId);
        Assert.Equal("New shelf", value.TextValue);
    }

    [Fact]
    public async Task ReplaceAsync_OnANonAttachmentItem_IsRejected()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                itemId,
                "Beans",
                "beans.txt",
                null,
                new MemoryStream([1, 2, 3])));

        Assert.Contains("not an attachment", exception.Message);
        Assert.Equal("Beans", (await Db.GetNodeAsync(itemId)).Name);
    }

    [Fact]
    public async Task ReplaceAsync_WhenThePayloadRowIsMissing_RejectsBeforeReadingTheStream()
    {
        Guid containerId = await Db.AddContainerAsync("Missing payload box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "gone.bin", null, new MemoryStream([1, 2, 3]));

        // A crafted or damaged database can keep the Attachment-kind item without
        // its payload row. The pre-check must reject it before the upload stream
        // is read, not treat the missing row as a zero-length replacement.
        await using (InventoryDbContext context = await Db.CreateContextAsync())
        {
            await context.Database.ExecuteSqlInterpolatedAsync(
                $"DELETE FROM ItemAttachments WHERE ItemId = {added.Id}");
        }

        ThrowingReadStream stream = new();
        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "gone.bin",
                "gone.bin",
                null,
                stream));

        Assert.Contains("attachment was not found", exception.Message);
        Assert.False(stream.WasRead);
    }

    [Fact]
    public async Task DeleteAsync_WithAStaleExpectedUpdatedAt_IsRejectedAndKeepsTheAttachment()
    {
        Guid containerId = await Db.AddContainerAsync("Delete concurrency box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "keep.txt", null, new MemoryStream(BuildBytes(40)));
        NodeDetails asRead = await Db.GetNodeAsync(added.Id);

        Db.Clock.Advance(TimeSpan.FromMinutes(1));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            added.Id,
            "Renamed by the app",
            asRead.TypeId,
            containerId,
            1,
            null,
            null,
            []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.DeleteAsync(added.Id, expectedUpdatedAt: asRead.UpdatedAt));

        Assert.Contains("changed since it was read", exception.Message);
        Assert.NotNull(await Db.Attachments.GetAsync(added.Id));
    }

    [Fact]
    public async Task DeleteAsync_RemovesTheAttachmentsFieldValues()
    {
        Guid fieldId = await AddStringFieldToAttachmentTypeAsync("Source");
        Guid containerId = await Db.AddContainerAsync("Delete fields box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId,
            "gone.txt",
            null,
            new MemoryStream([1, 2]),
            fieldValues: [TestInventory.Text(fieldId, "Shelf")]);

        await Db.Attachments.DeleteAsync(added.Id);

        await using InventoryDbContext context = await Db.CreateContextAsync();
        Assert.Empty(context.ItemFieldValues.Where(value => value.ItemId == added.Id));
        Assert.Null(await context.Items.SingleOrDefaultAsync(item => item.Id == added.Id));
    }

    [Fact]
    public async Task GetAsync_ForANonAttachmentItem_ReturnsNull()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);

        Assert.Null(await Db.Attachments.GetAsync(itemId));
    }

    [Fact]
    public async Task OpenReadAsync_ForANonAttachmentItem_IsRejected()
    {
        Guid itemId = await Db.AddItemAsync("Beans", ReservedContainers.UnallocatedId);

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.OpenReadAsync(itemId));

        Assert.Contains("attachment was not found", exception.Message);
    }

    [Fact]
    public async Task AddAsync_UnderUnallocated_IsAccepted()
    {
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            ReservedContainers.UnallocatedId,
            "loose.txt",
            null,
            new MemoryStream([1, 2, 3]));

        Assert.Equal(ReservedContainers.UnallocatedId, added.ContainerId);
        ItemAttachmentView listed = Assert.Single(
            await Db.Attachments.ListAsync(ReservedContainers.UnallocatedId));
        Assert.Equal(added.Id, listed.Id);
        Assert.Equal([1, 2, 3], await ReadAttachmentBytesAsync(added.Id));
    }

    /// <summary>
    /// Exposes a product defect: <c>ItemAttachmentService.ReplaceAsync</c> checks
    /// the target's byte budget but not its attachment count when
    /// <c>newContainerId</c> moves the item. The equivalent move path in
    /// <c>InventoryService</c> does enforce the count cap, so the replace+move
    /// path can leave a container with more than the documented maximum.
    /// </summary>
    [Fact]
    public async Task ReplaceAsync_MovingIntoAContainerAtItsAttachmentCountCap_IsRejected()
    {
        Guid sourceId = await Db.AddContainerAsync("Source box", ReservedContainers.MainId);
        Guid targetId = await Db.AddContainerAsync("Full target box", ReservedContainers.MainId);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            sourceId, "move.txt", null, new MemoryStream([1]));

        for (int index = 0; index < ItemContentRules.MaxAttachmentsPerContainer; index++)
        {
            await SeedStoredAttachmentAsync(targetId, length: 1);
        }

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                added.FileName,
                added.FileName,
                null,
                new MemoryStream([1, 2]),
                newContainerId: targetId));

        Assert.Contains(
            $"at most {ItemContentRules.MaxAttachmentsPerContainer} attachments",
            exception.Message);
        Assert.Equal(sourceId, (await Db.GetNodeAsync(added.Id)).ParentContainerId);
    }

    [Fact]
    public async Task ReplaceAsync_WithStaleExpectedUpdatedAt_ThrowsConflictRuleException()
    {
        Guid containerId = await Db.AddContainerAsync("Conflict box", ReservedContainers.MainId);
        byte[] original = BuildBytes(120);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "initial.txt", "text/plain", new MemoryStream(original));
        DateTimeOffset initialUpdatedAt = (await Db.GetNodeAsync(added.Id)).UpdatedAt;

        Db.Clock.Advance(TimeSpan.FromMinutes(2));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            added.Id,
            "Concurrent rename",
            BuiltInTypes.AttachmentItemTypeId,
            containerId,
            1,
            null,
            null,
            []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.ReplaceAsync(
                added.Id,
                "Dialog rename",
                "replacement.txt",
                "text/plain",
                new MemoryStream(BuildBytes(90)),
                expectedUpdatedAt: initialUpdatedAt));

        Assert.True(exception.IsConflict);
        Assert.Contains("changed since it was read", exception.Message);
        Assert.Equal("initial.txt", (await Db.Attachments.GetAsync(added.Id))!.FileName);
        Assert.Equal(original, await ReadAttachmentBytesAsync(added.Id));
    }

    [Fact]
    public async Task DeleteAsync_WithStaleExpectedUpdatedAt_ThrowsConflictRuleException()
    {
        Guid containerId = await Db.AddContainerAsync("Delete conflict box", ReservedContainers.MainId);
        byte[] original = BuildBytes(120);
        ItemAttachmentView added = await Db.Attachments.AddAsync(
            containerId, "keep.txt", "text/plain", new MemoryStream(original));
        DateTimeOffset initialUpdatedAt = (await Db.GetNodeAsync(added.Id)).UpdatedAt;

        Db.Clock.Advance(TimeSpan.FromMinutes(2));
        await Db.Inventory.UpdateItemAsync(new UpdateItemRequest(
            added.Id,
            "Concurrent rename",
            BuiltInTypes.AttachmentItemTypeId,
            containerId,
            1,
            null,
            null,
            []));

        InventoryRuleException exception = await Assert.ThrowsAsync<InventoryRuleException>(
            () => Db.Attachments.DeleteAsync(added.Id, expectedUpdatedAt: initialUpdatedAt));

        Assert.True(exception.IsConflict);
        Assert.Contains("changed since it was read", exception.Message);
        Assert.NotNull(await Db.Attachments.GetAsync(added.Id));
        Assert.Equal(original, await ReadAttachmentBytesAsync(added.Id));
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

    private async Task<byte[]> ReadAttachmentBytesAsync(Guid attachmentId)
    {
        using ItemAttachmentContent content = await Db.Attachments.OpenReadAsync(attachmentId);
        using MemoryStream buffer = new();
        await content.Content.CopyToAsync(buffer);
        return buffer.ToArray();
    }

    private static byte[] BuildBytes(int length, byte seed = 17)
    {
        byte[] bytes = new byte[length];

        for (int index = 0; index < bytes.Length; index++)
        {
            bytes[index] = (byte)((index * 31 + seed) % 251);
        }

        return bytes;
    }

    /// <summary>
    /// Writes a stored row whose counted <c>Length</c> is used only to place the
    /// container or database at a budget boundary; a real 10 MiB blob per row
    /// would make the test needlessly slow.
    /// </summary>
    private async Task SeedStoredAttachmentAsync(Guid containerId, long length)
    {
        await using InventoryDbContext context = await Db.CreateContextAsync();

        Item seedItem = new()
        {
            Id = Guid.NewGuid(),
            Name = "seed.bin",
            ItemTypeId = BuiltInTypes.AttachmentItemTypeId,
            ContainerId = containerId,
            Quantity = 1,
            CreatedAt = Db.Clock.GetUtcNow(),
            UpdatedAt = Db.Clock.GetUtcNow(),
        };

        context.Items.Add(seedItem);

        context.ItemAttachments.Add(new ItemAttachment
        {
            ItemId = seedItem.Id,
            FileName = "seed.bin",
            ContentType = null,
            Length = length,
            Sha256 = ItemContentRules.ComputeSha256([1]),
            Content = [1],
            CreatedAt = Db.Clock.GetUtcNow(),
        });

        await context.SaveChangesAsync();
    }

    /// <summary>A stream that fails the test if the service reads it.</summary>
    private sealed class ThrowingReadStream : Stream
    {
        public bool WasRead { get; private set; }

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            WasRead = true;
            throw new InvalidOperationException("The upload stream must not be read.");
        }

        public override void Flush()
        {
        }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private sealed class CapturingContextFactory : IDbContextFactory<InventoryDbContext>
    {
        private readonly DbContextOptions<InventoryDbContext> _options;

        public CapturingContextFactory(DbContextOptions<InventoryDbContext> options)
        {
            _options = options;
        }

        public InventoryDbContext CreateDbContext() => new(_options);

        public Task<InventoryDbContext> CreateDbContextAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateDbContext());
    }
}
