using System.Security.Claims;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Server.Security;
using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Http;

/// <summary>
/// Requires a live session cookie for every <c>/api</c> request except login and
/// logout. The user is re-read on each request, so deleting a user immediately
/// invalidates their open browser sessions even before the in-memory store is
/// pruned.
/// </summary>
internal sealed class SessionAuthenticationMiddleware
{
    private readonly RequestDelegate _next;

    public SessionAuthenticationMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(
        HttpContext context,
        WebSessionStore sessions,
        IAppUserService users)
    {
        if (!context.Request.Path.StartsWithSegments("/api") || IsPublic(context.Request.Path))
        {
            await _next(context);
            return;
        }

        string? token = context.Request.Cookies[SessionCookie.NameFor(context.Request)];

        if (token is null)
        {
            await RequireSignInAsync(context);
            return;
        }

        WebSession? session = sessions.Validate(token);

        if (session is null)
        {
            await RequireSignInAsync(context);
            return;
        }

        AppUserSummary? user = await users.GetAsync(session.UserId, context.RequestAborted);

        if (user is null)
        {
            sessions.Remove(token);
            await RequireSignInAsync(context);
            return;
        }

        AuthenticatedUser.Set(context, user);
        context.User = CreatePrincipal(user);
        await _next(context);
    }

    private static bool IsPublic(PathString path) =>
        string.Equals(path.Value, "/api/auth/login", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(path.Value, "/api/auth/logout", StringComparison.OrdinalIgnoreCase);

    private static Task RequireSignInAsync(HttpContext context) =>
        ApiProblem.WriteAsync(
            context,
            StatusCodes.Status401Unauthorized,
            "Authentication required",
            "Sign in to use the inventory API.");

    private static ClaimsPrincipal CreatePrincipal(AppUserSummary user) =>
        new(new ClaimsIdentity(
            [
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString("D")),
                new Claim(ClaimTypes.Name, user.UserName),
            ],
            authenticationType: "im_session"));
}
