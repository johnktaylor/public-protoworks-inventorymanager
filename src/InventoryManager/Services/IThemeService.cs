using InventoryManager.Core.Models;

namespace InventoryManager.Services;

/// <summary>Applies the user's theme choice to the Avalonia application.</summary>
public interface IThemeService
{
    void Apply(ThemePreference preference);
}
