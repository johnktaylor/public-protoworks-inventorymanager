using InventoryManager.Core.Models;

namespace InventoryManager.Mcp;

/// <summary>A node and the container chain that leads to it.</summary>
public sealed record NodeLocation(Guid Id, IReadOnlyList<ContainerPathNode> Path);
