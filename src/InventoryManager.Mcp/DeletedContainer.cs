using InventoryManager.Core.Models;

namespace InventoryManager.Mcp;

/// <summary>The container that a delete removed and what happened to its contents.</summary>
public sealed record DeletedContainer(Guid Id, string Name, DeleteContainerResult Result);
