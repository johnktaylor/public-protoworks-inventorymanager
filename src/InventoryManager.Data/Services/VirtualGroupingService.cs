using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace InventoryManager.Data.Services;

/// <summary>
/// Reads and persists the per-database global virtual-grouping flag and
/// per-container grouping overrides.
/// </summary>
public sealed class VirtualGroupingService : IVirtualGroupingService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;

    public VirtualGroupingService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        TimeProvider timeProvider)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider;
    }

    public async Task<bool> GetGlobalEnabledAsync(CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.DatabaseSettings
            .AsNoTracking()
            .Where(settings => settings.Id == DatabaseSettings.SingletonId)
            .Select(settings => settings.VirtualGroupingEnabled)
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task SetGlobalEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
    {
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
                VirtualGroupingEnabled = enabled,
                UpdatedAt = now,
            });
        }
        else
        {
            existing.VirtualGroupingEnabled = enabled;
            existing.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public async Task SetContainerModeAsync(
        Guid containerId,
        VirtualGroupingMode mode,
        CancellationToken cancellationToken = default)
    {
        if (!Enum.IsDefined(mode))
        {
            throw new InventoryRuleException("The virtual grouping mode is invalid.");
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

        container.VirtualGroupingMode = mode;
        container.UpdatedAt = _timeProvider.GetUtcNow();

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
