using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>The fixed System/Light/Dark theme catalogue.</summary>
public static class ThemeCatalog
{
    public static ThemeChoice System { get; } = new(ThemePreference.System, "System", "monitor");

    public static IReadOnlyList<ThemeChoice> All { get; } =
    [
        System,
        new(ThemePreference.Light, "Light", "sun"),
        new(ThemePreference.Dark, "Dark", "moon"),
    ];

    public static ThemeChoice For(ThemePreference preference) =>
        All.First(choice => choice.Preference == preference);
}
