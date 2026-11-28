using Avalonia;
using Avalonia.Styling;
using InventoryManager.Core.Models;

namespace InventoryManager.Services;

/// <summary>
/// The production theme boundary. Only this class maps a preference to an
/// Avalonia theme variant, keeping view models free of Avalonia types.
/// </summary>
public sealed class ThemeService : IThemeService
{
    public void Apply(ThemePreference preference)
    {
        if (Application.Current is not Application application)
        {
            return;
        }

        application.RequestedThemeVariant = preference switch
        {
            ThemePreference.Light => ThemeVariant.Light,
            ThemePreference.Dark => ThemeVariant.Dark,
            _ => ThemeVariant.Default,
        };
    }
}
