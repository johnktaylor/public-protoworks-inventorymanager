namespace InventoryManager.ViewModels;

/// <summary>What an item or container editor reports back after a successful save.</summary>
public sealed record EditorSaveResult(Guid NodeId, Guid ParentContainerId, bool IsNew);
