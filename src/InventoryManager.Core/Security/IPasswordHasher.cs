namespace InventoryManager.Core.Security;

/// <summary>
/// The password hashing seam used by the user store. The production
/// implementation delegates to <c>PasswordHasher</c>; tests can supply a
/// controllable implementation to interleave a password reset with a
/// rehash-on-login.
/// </summary>
public interface IPasswordHasher
{
    Task<string> HashAsync(string password, CancellationToken cancellationToken = default);

    Task<bool> VerifyAsync(
        string? password,
        string? encoded,
        CancellationToken cancellationToken = default);

    Task<bool> VerifyDummyAsync(
        string? password,
        CancellationToken cancellationToken = default);

    /// <summary>True when a stored hash uses weaker parameters than the current defaults.</summary>
    bool NeedsRehash(string? encoded);
}
