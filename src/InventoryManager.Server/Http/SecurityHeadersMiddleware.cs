using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Http;

/// <summary>
/// Adds the response headers every browser response needs. The CSP allows the
/// bundled SPA (external scripts, same-origin API calls, inline styles) but no
/// inline scripts, no framing, and no third-party origins. HSTS is sent only
/// over HTTPS.
/// </summary>
internal sealed class SecurityHeadersMiddleware
{
    private const string ContentSecurityPolicy =
        "default-src 'self'; " +
        "base-uri 'self'; " +
        "object-src 'none'; " +
        "frame-ancestors 'none'; " +
        "img-src 'self' data:; " +
        "font-src 'self' data:; " +
        "style-src 'self' 'unsafe-inline'; " +
        "script-src 'self'; " +
        "connect-src 'self'; " +
        "form-action 'self'";

    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public Task InvokeAsync(HttpContext context)
    {
        IHeaderDictionary headers = context.Response.Headers;
        headers["X-Content-Type-Options"] = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        headers["X-Frame-Options"] = "DENY";
        headers["Content-Security-Policy"] = ContentSecurityPolicy;
        headers["Cross-Origin-Resource-Policy"] = "same-origin";
        headers["Cross-Origin-Opener-Policy"] = "same-origin";

        if (context.Request.IsHttps)
        {
            headers["Strict-Transport-Security"] = "max-age=31536000";
        }

        if (context.Request.Path.StartsWithSegments("/api"))
        {
            // Inventory data and credentials must never be cached by a browser or
            // an intermediary.
            headers["Cache-Control"] = "no-store";
        }

        return _next(context);
    }
}
