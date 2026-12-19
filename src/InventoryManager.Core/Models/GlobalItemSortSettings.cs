using InventoryManager.Core.Domain;

namespace InventoryManager.Core.Models;

/// <summary>
/// Database-wide default sorting settings for items and virtual groups inside containers.
/// </summary>
public sealed record GlobalItemSortSettings(ItemSortField Field, SortDirection Direction);
