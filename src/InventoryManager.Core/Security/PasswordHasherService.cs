namespace InventoryManager.Core.Security;

/// <summary>
/// Production <see cref="IPasswordHasher"/> over the stateless
/// <see cref="PasswordHasher"/> helpers.
/// </summary>
public sealed class PasswordHasherService : IPasswordHasher
{
    public Task<string> HashAsync(string password, CancellationToken cancellationToken = default) =>
        PasswordHasher.HashAsync(password, cancellationToken);

    public Task<bool> VerifyAsync(
        string? password,
        string? encoded,
        CancellationToken cancellationToken = default) =>
        PasswordHasher.VerifyAsync(password, encoded, cancellationToken);

    public Task<bool> VerifyDummyAsync(
        string? password,
        CancellationToken cancellationToken = default) =>
        PasswordHasher.VerifyDummyAsync(password, cancellationToken);

    public bool NeedsRehash(string? encoded) => PasswordHasher.NeedsRehash(encoded);
}
