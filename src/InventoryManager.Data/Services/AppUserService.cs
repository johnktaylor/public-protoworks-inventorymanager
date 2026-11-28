using System.Diagnostics;
using System.Text;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using InventoryManager.Core.Models;
using InventoryManager.Core.Security;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Stores web users in the active inventory database. Every call opens its own
/// context; no context or hash is cached. User names are NFC-normalised and
/// unique ignoring case, and the password is stored only as a PBKDF2 hash.
/// </summary>
public sealed class AppUserService : IAppUserService
{
    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;
    private readonly TimeProvider _timeProvider;
    private readonly IPasswordHasher _passwordHasher;

    public AppUserService(
        IDbContextFactory<InventoryDbContext> contextFactory,
        TimeProvider timeProvider,
        IPasswordHasher? passwordHasher = null)
    {
        _contextFactory = contextFactory;
        _timeProvider = timeProvider;
        _passwordHasher = passwordHasher ?? new PasswordHasherService();
    }

    public async Task<IReadOnlyList<AppUserSummary>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.AppUsers
            .AsNoTracking()
            .OrderBy(user => user.UserName)
            .Select(user => new AppUserSummary(user.Id, user.UserName, user.CreatedAt, user.UpdatedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<AppUserSummary?> GetAsync(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        return await context.AppUsers
            .AsNoTracking()
            .Where(user => user.Id == id)
            .Select(user => new AppUserSummary(user.Id, user.UserName, user.CreatedAt, user.UpdatedAt))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<AppUserSummary> CreateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default)
    {
        string name = NameRules.NormalizeUserName(userName);
        PasswordRules.Validate(password);
        string passwordHash = await _passwordHasher.HashAsync(password, cancellationToken);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await EnsureNameAvailableAsync(context, name, exceptId: null, cancellationToken);

        DateTimeOffset now = _timeProvider.GetUtcNow();
        AppUser user = new()
        {
            Id = Guid.NewGuid(),
            UserName = name,
            PasswordHash = passwordHash,
            CreatedAt = now,
            UpdatedAt = now,
        };

        context.AppUsers.Add(user);
        await SaveAsync(context, cancellationToken);

        return ToSummary(user);
    }

    public async Task<AppUserSummary> RenameAsync(
        Guid id,
        string userName,
        CancellationToken cancellationToken = default)
    {
        string name = NameRules.NormalizeUserName(userName);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        AppUser user = await FindAsync(context, id, cancellationToken);
        await EnsureNameAvailableAsync(context, name, id, cancellationToken);

        user.UserName = name;
        user.UpdatedAt = _timeProvider.GetUtcNow();
        await SaveAsync(context, cancellationToken);

        return ToSummary(user);
    }

    public async Task ChangePasswordAsync(
        Guid id,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        AppUser user = await FindAsync(context, id, cancellationToken);

        bool currentIsValid = await _passwordHasher.VerifyAsync(
            currentPassword,
            user.PasswordHash,
            cancellationToken);

        if (!currentIsValid)
        {
            // Generic on purpose: the caller is already authenticated, but the
            // message still must not distinguish a wrong password from any other
            // credential failure.
            throw new AuthenticationFailedException("The current password is incorrect.");
        }

        PasswordRules.Validate(newPassword);
        user.PasswordHash = await _passwordHasher.HashAsync(newPassword, cancellationToken);
        user.UpdatedAt = _timeProvider.GetUtcNow();
        await SaveAsync(context, cancellationToken);
    }

    public async Task ResetPasswordAsync(
        Guid id,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        PasswordRules.Validate(newPassword);
        string passwordHash = await _passwordHasher.HashAsync(newPassword, cancellationToken);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        AppUser user = await FindAsync(context, id, cancellationToken);

        user.PasswordHash = passwordHash;
        user.UpdatedAt = _timeProvider.GetUtcNow();
        await SaveAsync(context, cancellationToken);
    }

    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        AppUser user = await FindAsync(context, id, cancellationToken);

        // Delete first, then count. Within one transaction the count sees the
        // uncommitted delete, and SQLite's writer lock serialises two concurrent
        // deletes, so the last user can never be removed.
        context.AppUsers.Remove(user);
        await SaveAsync(context, cancellationToken);

        int remaining = await context.AppUsers.CountAsync(cancellationToken);

        if (remaining == 0)
        {
            await transaction.RollbackAsync(cancellationToken);

            throw new InventoryRuleException(
                "The last user cannot be deleted. Add another user first.");
        }

        await transaction.CommitAsync(cancellationToken);
    }

    public async Task<AppUserSummary?> AuthenticateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default)
    {
        string candidate = NormalizeLoginName(userName);

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        // A per-database user list is small, and matching in memory folds case
        // the same way on every platform. SQLite's NOCASE only folds ASCII.
        var users = await context.AppUsers
            .AsNoTracking()
            .Select(row => new
            {
                row.Id,
                row.UserName,
                row.PasswordHash,
                row.CreatedAt,
                row.UpdatedAt,
            })
            .ToListAsync(cancellationToken);

        var user = users.FirstOrDefault(
            row => string.Equals(row.UserName, candidate, StringComparison.OrdinalIgnoreCase));

        if (user is null)
        {
            await _passwordHasher.VerifyDummyAsync(password, cancellationToken);
            return null;
        }

        bool passwordIsValid = await _passwordHasher.VerifyAsync(
            password,
            user.PasswordHash,
            cancellationToken);

        if (!passwordIsValid)
        {
            return null;
        }

        DateTimeOffset updatedAt = user.UpdatedAt;

        if (_passwordHasher.NeedsRehash(user.PasswordHash))
        {
            DateTimeOffset? rehashedAt = await TryConditionalRehashAsync(
                user.Id,
                user.PasswordHash,
                password,
                cancellationToken);

            if (rehashedAt is not null)
            {
                updatedAt = rehashedAt.Value;
            }
        }

        return new AppUserSummary(user.Id, user.UserName, user.CreatedAt, updatedAt);
    }

    private static async Task<AppUser> FindAsync(
        InventoryDbContext context,
        Guid id,
        CancellationToken cancellationToken)
    {
        return await context.AppUsers.FirstOrDefaultAsync(user => user.Id == id, cancellationToken)
            ?? throw new InventoryRuleException("The user was not found.");
    }

    private static async Task EnsureNameAvailableAsync(
        InventoryDbContext context,
        string name,
        Guid? exceptId,
        CancellationToken cancellationToken)
    {
        var users = await context.AppUsers
            .AsNoTracking()
            .Select(user => new { user.Id, user.UserName })
            .ToListAsync(cancellationToken);

        bool taken = users.Any(user =>
            (exceptId is not Guid except || user.Id != except) &&
            string.Equals(user.UserName, name, StringComparison.OrdinalIgnoreCase));

        if (taken)
        {
            throw new InventoryRuleException("A user with that name already exists.");
        }
    }

    /// <summary>
    /// Upgrades an old hash only while the stored hash is still the one that was
    /// verified. The conditional UPDATE is one atomic statement: a password reset
    /// or change that commits before it matches zero rows and is left untouched.
    /// </summary>
    private async Task<DateTimeOffset?> TryConditionalRehashAsync(
        Guid id,
        string expectedHash,
        string password,
        CancellationToken cancellationToken)
    {
        try
        {
            string newHash = await _passwordHasher.HashAsync(password, cancellationToken);
            DateTimeOffset updatedAt = _timeProvider.GetUtcNow();

            await using InventoryDbContext context =
                await _contextFactory.CreateDbContextAsync(cancellationToken);

            int updated = await context.AppUsers
                .Where(user => user.Id == id && user.PasswordHash == expectedHash)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(user => user.PasswordHash, newHash)
                        .SetProperty(user => user.UpdatedAt, updatedAt),
                    cancellationToken);

            return updated == 1 ? updatedAt : null;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception exception)
        {
            // A hash upgrade is best-effort and must never fail a valid login.
            Trace.TraceWarning($"A password hash could not be upgraded: {exception.GetType().Name}");
            return null;
        }
    }

    private static async Task SaveAsync(InventoryDbContext context, CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsDuplicateUserName(exception))
        {
            // The database's unique index is the final guard when two writers
            // race past the in-memory check above.
            throw new InventoryRuleException("A user with that name already exists.");
        }
    }

    private static bool IsDuplicateUserName(DbUpdateException exception) =>
        exception.InnerException is SqliteException sqlite &&
        sqlite.SqliteErrorCode == 19 &&
        sqlite.Message.Contains("AppUsers.UserName", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeLoginName(string? userName)
    {
        if (string.IsNullOrWhiteSpace(userName))
        {
            return string.Empty;
        }

        string normalized = userName.Normalize(NormalizationForm.FormC).Trim();

        return normalized.Length > NameRules.MaxUserNameLength
            ? string.Empty
            : normalized;
    }

    private static AppUserSummary ToSummary(AppUser user) =>
        new(user.Id, user.UserName, user.CreatedAt, user.UpdatedAt);
}
