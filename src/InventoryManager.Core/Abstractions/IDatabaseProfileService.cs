using InventoryManager.Core.Models;

namespace InventoryManager.Core.Abstractions;

/// <summary>
/// Reads and updates the active database's default inventory profile.
/// </summary>
public interface IDatabaseProfileService
{
    IReadOnlyList<InventoryProfileSummary> GetProfiles();

    Task<string> GetDefaultProfileKeyAsync(CancellationToken cancellationToken = default);

    Task SetDefaultProfileAsync(string profileKey, CancellationToken cancellationToken = default);
}
