using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>A selectable application theme with its display icon.</summary>
public sealed record ThemeChoice(ThemePreference Preference, string Label, string IconKey);
