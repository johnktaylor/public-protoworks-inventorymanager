using InventoryManager.Core.Models;
using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Security;

/// <summary>
/// Carries the authenticated user from the session middleware to the endpoint
/// that handles the request, without a second database read.
/// </summary>
internal static class AuthenticatedUser
{
    private static readonly object _key = new();

    public static void Set(HttpContext context, AppUserSummary user) =>
        context.Items[_key] = user;

    /// <summary>
    /// Returns the authenticated user. The session middleware rejects a request
    /// without one, so reaching this with no user is a programming error.
    /// </summary>
    public static AppUserSummary Require(HttpContext context) =>
        context.Items.TryGetValue(_key, out object? value) && value is AppUserSummary user
            ? user
            : throw new InvalidOperationException("The request has no authenticated user.");
}
