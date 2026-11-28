using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Web users stored in the active inventory database. User management is
/// desktop-only; the web API uses this service to authenticate and to change a
/// password. Hashes are never returned to callers.
/// </summary>
public interface IAppUserService
{
    Task<IReadOnlyList<AppUserSummary>> ListAsync(CancellationToken cancellationToken = default);

    Task<AppUserSummary?> GetAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Creates a user. The name is trimmed, must be unique ignoring case, and the
    /// password must satisfy <c>PasswordRules</c>.
    /// </summary>
    Task<AppUserSummary> CreateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default);

    Task<AppUserSummary> RenameAsync(
        Guid id,
        string userName,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// Verifies the current password and replaces it. Throws
    /// <c>AuthenticationFailedException</c> when the current password is wrong and
    /// <c>InventoryRuleException</c> when the new one breaks the policy.
    /// </summary>
    Task ChangePasswordAsync(
        Guid id,
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default);

    /// <summary>Replaces a password without the current one. Desktop-only.</summary>
    Task ResetPasswordAsync(
        Guid id,
        string newPassword,
        CancellationToken cancellationToken = default);

    /// <summary>Deletes a user. The last remaining user cannot be deleted.</summary>
    Task DeleteAsync(Guid id, CancellationToken cancellationToken = default);

    /// <summary>
    /// Returns the matching user, or null. An unknown user name still performs a
    /// dummy password verification so timing does not reveal whether it exists.
    /// </summary>
    Task<AppUserSummary?> AuthenticateAsync(
        string userName,
        string password,
        CancellationToken cancellationToken = default);
}
