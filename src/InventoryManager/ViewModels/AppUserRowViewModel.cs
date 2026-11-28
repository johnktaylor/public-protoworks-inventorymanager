using System.Globalization;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>One row in the web users window.</summary>
public sealed record AppUserRowViewModel(
    Guid Id,
    string UserName,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt)
{
    public static AppUserRowViewModel FromSummary(AppUserSummary user) =>
        new(user.Id, user.UserName, user.CreatedAt, user.UpdatedAt);

    public string CreatedText =>
        CreatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);

    public string UpdatedText =>
        UpdatedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
}
