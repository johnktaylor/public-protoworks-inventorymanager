namespace InventoryManager.Core.Models;

/// <summary>One checklist entry read from a List item, in display order.</summary>
public sealed record ItemListEntryView(Guid Id, string Text, bool IsChecked, int DisplayOrder);
