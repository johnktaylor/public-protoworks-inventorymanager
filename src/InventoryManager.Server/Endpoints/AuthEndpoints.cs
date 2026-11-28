using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Server.Dtos;
using InventoryManager.Server.Http;
using InventoryManager.Server.Security;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace InventoryManager.Server.Endpoints;

/// <summary>Login, logout, the current user, and password changes.</summary>
internal static class AuthEndpoints
{
    public static void MapAuthEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/auth/login", LoginAsync);
        endpoints.MapPost("/api/auth/logout", Logout);
        endpoints.MapGet("/api/auth/me", Me);
        endpoints.MapPost("/api/auth/change-password", ChangePasswordAsync);
    }

    private static async Task<IResult> LoginAsync(
        HttpContext context,
        IAppUserService users,
        WebSessionStore sessions,
        LoginRateLimiter limiter,
        CancellationToken cancellationToken)
    {
        string clientKey = LoginRateLimiter.ClientKeyFor(context.Connection.RemoteIpAddress);

        if (!limiter.TryAcquire(clientKey))
        {
            context.Response.Headers.RetryAfter = "300";
            return Results.Problem(
                statusCode: StatusCodes.Status429TooManyRequests,
                title: "Too many attempts",
                detail: "Too many login attempts. Try again in a few minutes.");
        }

        LoginRequest request = await JsonRequest.ReadAsync<LoginRequest>(context, cancellationToken);

        AppUserSummary? user = await users.AuthenticateAsync(
            request.UserName ?? string.Empty,
            request.Password ?? string.Empty,
            cancellationToken);

        if (user is null)
        {
            // One generic answer for an unknown name and a wrong password.
            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Authentication failed",
                detail: "The user name or password is incorrect.");
        }

        limiter.Reset(clientKey);

        string token = sessions.Create(user.Id);
        context.Response.Cookies.Append(
            SessionCookie.NameFor(context.Request),
            token,
            SessionCookie.Create(context.Request));

        return Results.NoContent();
    }

    private static IResult Logout(HttpContext context, WebSessionStore sessions)
    {
        string name = SessionCookie.NameFor(context.Request);
        string? token = context.Request.Cookies[name];

        if (token is not null)
        {
            sessions.Remove(token);
        }

        // Idempotent: clearing an already absent cookie is still a success.
        context.Response.Cookies.Delete(name, SessionCookie.Create(context.Request));
        return Results.NoContent();
    }

    private static IResult Me(HttpContext context)
    {
        AppUserSummary user = AuthenticatedUser.Require(context);
        return Results.Ok(new AuthenticatedUserDto(user.Id, user.UserName));
    }

    private static async Task<IResult> ChangePasswordAsync(
        HttpContext context,
        IAppUserService users,
        WebSessionStore sessions,
        CancellationToken cancellationToken)
    {
        AppUserSummary user = AuthenticatedUser.Require(context);
        ChangePasswordRequest request =
            await JsonRequest.ReadAsync<ChangePasswordRequest>(context, cancellationToken);

        if (string.IsNullOrEmpty(request.CurrentPassword) || string.IsNullOrEmpty(request.NewPassword))
        {
            return ApiResults.BadRequest("currentPassword and newPassword are required.");
        }

        // A wrong current password throws AuthenticationFailedException (401); a
        // policy failure throws InventoryRuleException (400).
        await users.ChangePasswordAsync(
            user.Id,
            request.CurrentPassword,
            request.NewPassword,
            cancellationToken);

        // Every other browser session for this user is now stale.
        string? token = context.Request.Cookies[SessionCookie.NameFor(context.Request)];
        sessions.RemoveForUser(user.Id, exceptToken: token);

        return Results.NoContent();
    }
}
