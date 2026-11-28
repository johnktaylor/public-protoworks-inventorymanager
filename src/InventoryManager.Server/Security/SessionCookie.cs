using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Security;

/// <summary>
/// The session cookie's names and the attributes it is always set with.
/// </summary>
/// <remarks>
/// HTTPS uses the <c>__Host-</c> prefix, which browsers only accept together
/// with <c>Secure</c>, <c>Path=/</c>, and no <c>Domain</c>; all three hold here.
/// Plain-HTTP loopback or LAN sessions use the unprefixed name because a
/// <c>__Host-</c> cookie would be rejected without <c>Secure</c>. The two names
/// are deliberately separate so an HTTP cookie can never be sent to an HTTPS
/// origin, and vice versa.
/// </remarks>
internal static class SessionCookie
{
    /// <summary>Used on HTTPS.</summary>
    public const string SecureName = "__Host-im_session";

    /// <summary>Used on plain HTTP, where a <c>__Host-</c> cookie is not allowed.</summary>
    public const string InsecureName = "im_session";

    public static string NameFor(HttpRequest request) =>
        request.IsHttps ? SecureName : InsecureName;

    /// <summary>
    /// HttpOnly and SameSite=Strict on every cookie. Secure is added only when
    /// the request arrived over HTTPS, because a Secure cookie would be rejected
    /// by a plain-HTTP loopback development session.
    /// </summary>
    public static CookieOptions Create(HttpRequest request) => new()
    {
        HttpOnly = true,
        SameSite = SameSiteMode.Strict,
        Secure = request.IsHttps,
        Path = "/",
        IsEssential = true,
    };
}
