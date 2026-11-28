namespace InventoryManager.Core.Models;

/// <summary>
/// One checklist entry supplied by a caller for a List item.
/// <paramref name="Id"/> is optional: when it names an entry that already
/// belongs to the List item the entry keeps its id; otherwise a new id is
/// assigned. Its position in the list becomes the display order.
/// </summary>
public sealed record ItemListEntryInput(Guid? Id, string Text, bool IsChecked);
