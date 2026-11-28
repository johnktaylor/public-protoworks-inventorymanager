namespace InventoryManager.Core.Domain;

/// <summary>
/// A web user stored inside one inventory database. The password is never stored
/// in clear text: <see cref="PasswordHash"/> holds a PHC-style PBKDF2 hash.
/// Users are managed from the desktop app only; the web API can authenticate
/// them but never lists or edits them.
/// </summary>
public sealed class AppUser
{
    public Guid Id { get; set; }

    /// <summary>Trimmed display name, unique within the database ignoring case.</summary>
    public string UserName { get; set; } = string.Empty;

    /// <summary>PBKDF2-HMAC-SHA256 hash produced by <c>PasswordHasher</c>.</summary>
    public string PasswordHash { get; set; } = string.Empty;

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
