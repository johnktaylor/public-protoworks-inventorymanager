namespace InventoryManager.Core.Models;

/// <summary>
/// A web user as the desktop user manager and the API see it. The password hash
/// never leaves the data layer.
/// </summary>
public sealed record AppUserSummary(
    Guid Id,
    string UserName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);
