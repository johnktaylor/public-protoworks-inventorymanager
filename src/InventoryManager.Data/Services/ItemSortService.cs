using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace InventoryManager.Data.Services;

/// <summary>
/// Reads and persists the per-database global item-sort settings and
/// per-container sort overrides.
/// </summary>
public sealed class ItemSortService : IItemSortService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;

    public ItemSortService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider;
    }

    public async Task<GlobalItemSortSettings> GetGlobalSortAsync(CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var row = await context.DatabaseSettings
            .AsNoTracking()
            .Where(settings => settings.Id == DatabaseSettings.SingletonId)
            .Select(settings => new { settings.ItemSortField, settings.ItemSortDirection })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? new GlobalItemSortSettings(ItemSortField.Name, SortDirection.Ascending)
            : new GlobalItemSortSettings(row.ItemSortField, row.ItemSortDirection);
    }

    public async Task SetGlobalSortAsync(
        ItemSortField field,
        SortDirection direction,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(field))
        {
            throw new InventoryRuleException("The item sort field is invalid.");
        }

        if (!Enum.IsDefined(direction))
        {
            throw new InventoryRuleException("The item sort direction is invalid.");
        }

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction =
            await context.Database.BeginTransactionAsync(cancellationToken);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        DatabaseSettings? existing = await context.DatabaseSettings
            .FirstOrDefaultAsync(settings => settings.Id == DatabaseSettings.SingletonId, cancellationToken);

        if (existing is null)
        {
            context.DatabaseSettings.Add(new DatabaseSettings
            {
                Id = DatabaseSettings.SingletonId,
                DefaultProfileKey = BuiltInTypes.DefaultProfileKey,
                ItemSortField = field,
                ItemSortDirection = direction,
                UpdatedAt = now,
            });
        }
        else
        {
            existing.ItemSortField = field;
            existing.ItemSortDirection = direction;
            existing.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetContainerSortAsync(
        Guid containerId,
        ContainerItemSortField field,
        ContainerSortDirection direction,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(field))
        {
            throw new InventoryRuleException("The container item sort field is invalid.");
        }

        if (!Enum.IsDefined(direction))
        {
            throw new InventoryRuleException("The container item sort direction is invalid.");
        }

        if (containerId == ReservedContainers.RootId)
        {
            throw new InventoryRuleException("Root cannot hold items.");
        }

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using IDbContextTransaction transaction =
            await context.Database.BeginTransactionAsync(cancellationToken);

        Container container = await context.Containers
            .FirstOrDefaultAsync(row => row.Id == containerId, cancellationToken)
            ?? throw new InventoryRuleException("The container was not found.");

        container.ItemSortField = field;
        container.ItemSortDirection = direction;
        container.UpdatedAt = _timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
