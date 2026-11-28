using System.Security.Cryptography;
using System.Text;

namespace InventoryManager.Server.Security;

/// <summary>
/// One authenticated browser session. The session id is the SHA-256 of the token
/// in the cookie; the raw token is never stored, so a memory dump of the store
/// cannot be replayed.
/// </summary>
internal sealed class WebSession
{
    public WebSession(Guid userId, DateTimeOffset createdAt)
    {
        UserId = userId;
        CreatedAt = createdAt;
        LastSeenAt = createdAt;
    }

    public Guid UserId { get; }

    public DateTimeOffset CreatedAt { get; }

    public DateTimeOffset LastSeenAt { get; set; }

    /// <summary>Lower-case hexadecimal SHA-256 of the cookie token.</summary>
    public static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
}
