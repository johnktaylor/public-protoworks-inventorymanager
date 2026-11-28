namespace InventoryManager.ViewModels;

/// <summary>A selectable parent container in an editor, labelled with its path.</summary>
public sealed record ParentOption(Guid Id, string Label, Guid? ParentContainerId, bool IsSystem);
