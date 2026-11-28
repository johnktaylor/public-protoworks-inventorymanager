using InventoryManager.Data;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace InventoryManager.Tests.Support;

/// <summary>
/// A stable textual snapshot of everything import/export is allowed to touch,
/// used to prove a failed import or a read-only export changed nothing.
/// </summary>
public static class DatabaseSnapshot
{
    public static async Task<string> CaptureAsync(TestDatabase database)
    {
        await using InventoryDbContext context = await database.CreateContextAsync();

        List<string> containerTypes = await context.ContainerTypes
            .AsNoTracking()
            .OrderBy(type => type.Id)
            .Select(type => $"{type.Id}|{type.Name}|{type.IsBuiltIn}|{type.IsSystem}|{type.DisplayOrder}|{type.IconKey}")
            .ToListAsync();

        List<string> itemTypes = await context.ItemTypes
            .AsNoTracking()
            .OrderBy(type => type.Id)
            .Select(type => $"{type.Id}|{type.Name}|{type.Kind}|{type.IsBuiltIn}|{type.DisplayOrder}|{type.IconKey}")
            .ToListAsync();

        List<string> containerDefinitions = await context.ContainerFieldDefinitions
            .AsNoTracking()
            .OrderBy(definition => definition.Id)
            .Select(definition => $"{definition.Id}|{definition.ContainerTypeId}|{definition.Name}|{definition.FieldType}|{definition.IsRequired}|{definition.DisplayOrder}")
            .ToListAsync();

        List<string> itemDefinitions = await context.ItemFieldDefinitions
            .AsNoTracking()
            .OrderBy(definition => definition.Id)
            .Select(definition => $"{definition.Id}|{definition.ItemTypeId}|{definition.Name}|{definition.FieldType}|{definition.IsRequired}|{definition.DisplayOrder}")
            .ToListAsync();

        List<string> containers = await context.Containers
            .AsNoTracking()
            .OrderBy(container => container.Id)
            .Select(container => $"{container.Id}|{container.Name}|{container.ContainerTypeId}|{container.ParentContainerId}|{container.CreatedAt:O}|{container.UpdatedAt:O}")
            .ToListAsync();

        List<string> itemNotes = await context.ItemNotes
            .AsNoTracking()
            .OrderBy(note => note.ItemId)
            .Select(note => $"{note.ItemId}|{note.Text}")
            .ToListAsync();

        List<string> listEntries = await context.ItemListEntries
            .AsNoTracking()
            .OrderBy(item => item.Id)
            .Select(item => $"{item.Id}|{item.ItemId}|{item.Text}|{item.IsChecked}|{item.DisplayOrder}|{item.CreatedAt:O}|{item.UpdatedAt:O}")
            .ToListAsync();

        // The stored hash identifies the bytes without holding every attachment
        // in memory to build the snapshot.
        List<string> attachments = await context.ItemAttachments
            .AsNoTracking()
            .OrderBy(attachment => attachment.ItemId)
            .Select(attachment => $"{attachment.ItemId}|{attachment.FileName}|{attachment.ContentType}|{attachment.Length}|{attachment.Sha256}|{attachment.CreatedAt:O}")
            .ToListAsync();

        List<string> items = await context.Items
            .AsNoTracking()
            .OrderBy(item => item.Id)
            .Select(item => $"{item.Id}|{item.Name}|{item.ItemTypeId}|{item.ContainerId}|{item.Quantity}|{item.ExpiryDate}|{item.MaintenanceDate}|{item.CreatedAt:O}|{item.UpdatedAt:O}")
            .ToListAsync();

        List<string> containerValues = await context.ContainerFieldValues
            .AsNoTracking()
            .OrderBy(value => value.Id)
            .Select(value => $"{value.Id}|{value.ContainerId}|{value.FieldDefinitionId}|{value.NumberValue}|{value.TextValue}")
            .ToListAsync();

        List<string> itemValues = await context.ItemFieldValues
            .AsNoTracking()
            .OrderBy(value => value.Id)
            .Select(value => $"{value.Id}|{value.ItemId}|{value.FieldDefinitionId}|{value.NumberValue}|{value.TextValue}")
            .ToListAsync();

        // The movement log is append-only history, so a read, export, import, or
        // failed write must leave every row exactly as it was.
        List<string> movements = await context.MovementLogEntries
            .AsNoTracking()
            .OrderBy(entry => entry.Sequence)
            .Select(entry =>
                $"{entry.Sequence}|{entry.NodeId}|{entry.NodeKind}|{entry.NodeName}|" +
                $"{entry.FromContainerId}|{entry.FromContainerName}|{entry.ToContainerId}|" +
                $"{entry.ToContainerName}|{entry.MovedAt:O}|{entry.PreviousHash}|{entry.Hash}")
            .ToListAsync();

        // The consumption log is local-only history too. A read, export, import,
        // or failed write must leave every row exactly as it was.
        string consumption = await CaptureConsumptionLogAsync(context);

        return string.Join(
            "\n",
            new[]
            {
                "containerTypes:" + string.Join(";", containerTypes),
                "itemTypes:" + string.Join(";", itemTypes),
                "containerDefinitions:" + string.Join(";", containerDefinitions),
                "itemDefinitions:" + string.Join(";", itemDefinitions),
                "containers:" + string.Join(";", containers),
                "itemNotes:" + string.Join(";", itemNotes),
                "listEntries:" + string.Join(";", listEntries),
                "attachments:" + string.Join(";", attachments),
                "items:" + string.Join(";", items),
                "containerValues:" + string.Join(";", containerValues),
                "itemValues:" + string.Join(";", itemValues),
                "movements:" + string.Join(";", movements),
                "consumptionLog:" + consumption,
            });
    }

    /// <summary>
    /// A stable textual snapshot of the consumption log only. Import and export
    /// tests use it to prove the target's local history survives untouched while
    /// the rest of the target database changes.
    /// </summary>
    public static async Task<string> CaptureConsumptionLogAsync(TestDatabase database)
    {
        await using InventoryDbContext context = await database.CreateContextAsync();
        return await CaptureConsumptionLogAsync(context);
    }

    public static async Task AssertUnchangedAsync(TestDatabase database, string before)
    {
        string after = await CaptureAsync(database);
        Assert.Equal(before, after);
    }

    private static async Task<string> CaptureConsumptionLogAsync(InventoryDbContext context)
    {
        List<string> rows = await context.ConsumptionLogEntries
            .AsNoTracking()
            .OrderBy(entry => entry.Id)
            .Select(entry =>
                $"{entry.Id}|{entry.ItemId}|{entry.ItemName}|{entry.TypeName}|" +
                $"{entry.ContainerId}|{entry.ContainerName}|{entry.Quantity}|{entry.ConsumedAt:O}")
            .ToListAsync();

        return string.Join(";", rows);
    }
}
