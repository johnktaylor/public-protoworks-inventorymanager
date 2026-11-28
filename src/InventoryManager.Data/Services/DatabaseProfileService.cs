using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace InventoryManager.Data.Services;

/// <summary>
/// Reads and persists the active database's default inventory profile.
/// </summary>
public sealed class DatabaseProfileService : IDatabaseProfileService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IInventoryProfileCatalog _profileCatalog;

    public DatabaseProfileService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        TimeProvider timeProvider,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider;
        _profileCatalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;
    }

    public IReadOnlyList<InventoryProfileSummary> GetProfiles() => _profileCatalog.Profiles;

    public async Task<string> GetDefaultProfileKeyAsync(CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        string? stored = await context.DatabaseSettings
            .AsNoTracking()
            .Where(settings => settings.Id == DatabaseSettings.SingletonId)
            .Select(settings => settings.DefaultProfileKey)
            .SingleOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(stored))
        {
            return BuiltInTypes.DefaultProfileKey;
        }

        try
        {
            return InventoryProfileLoader.NormalizeProfileKey(stored);
        }
        catch (InventoryRuleException)
        {
            return BuiltInTypes.DefaultProfileKey;
        }
    }

    public async Task SetDefaultProfileAsync(string profileKey, CancellationToken cancellationToken = default)
    {
        string normalized = InventoryProfileLoader.NormalizeProfileKey(profileKey);

        if (!_profileCatalog.HasProfile(normalized))
        {
            throw new InventoryRuleException($"Unknown inventory profile '{normalized}'.");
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
                DefaultProfileKey = normalized,
                UpdatedAt = now,
            });
        }
        else
        {
            existing.DefaultProfileKey = normalized;
            existing.UpdatedAt = now;
        }

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }
}
