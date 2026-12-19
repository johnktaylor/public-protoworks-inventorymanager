using System.Diagnostics.CodeAnalysis;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Provides the loaded inventory management profiles and their merged type definitions.
/// </summary>
public interface IInventoryProfileCatalog
{
    IReadOnlyList<InventoryProfileSummary> Profiles { get; }

    IReadOnlyList<ProfileItemTypeDefinition> ItemTypes { get; }

    IReadOnlyList<ProfileContainerTypeDefinition> ContainerTypes { get; }

    IReadOnlyList<ProfileIconDefinition> Icons { get; }

    IReadOnlyList<string> LoadWarnings { get; }

    bool HasProfile(string? profileKey);

    InventoryProfileSummary? FindProfile(string? profileKey);

    bool IsKnownIconKey(string? iconKey);

    bool TryGetIcon(string? iconKey, [NotNullWhen(true)] out ProfileIconDefinition? icon);

    IReadOnlyList<string> GetItemTypeProfileKeys(Guid itemTypeId);

    IReadOnlyList<string> GetContainerTypeProfileKeys(Guid containerTypeId);

    string? GetDefaultItemIconKey(string typeName);

    string? GetDefaultContainerIconKey(string typeName);

    string? ResolveKeywordIconKey(string typeName);
}
