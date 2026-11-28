using System.Security.Cryptography;
using System.Text;

namespace InventoryManager.Core.Domain;

/// <summary>
/// Produces ids that are stable across machines, installs, and databases.
/// Built-in types and their field definitions need stable ids so that two
/// databases can be merged without duplicating them.
/// </summary>
/// <remarks>
/// The id is the first 16 bytes of SHA-256 over a canonical string. This is
/// deliberately not random: changing the input format or the algorithm changes
/// every built-in id, so both are part of the on-disk contract. Do not edit.
///
/// The canonical prefix intentionally keeps the legacy <c>PantryManager</c>
/// namespace after the application was renamed. It is an opaque on-disk
/// identifier, not a display name; changing it would orphan every built-in
/// type and field definition in existing databases.
/// </remarks>
public static class StableIds
{
    private const string CanonicalPrefix = "PantryManager";

    public static Guid Create(string category, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(category);
        ArgumentException.ThrowIfNullOrWhiteSpace(name);

        byte[] input = Encoding.UTF8.GetBytes($"{CanonicalPrefix}/{category}/{name}");
        byte[] hash = SHA256.HashData(input);
        return new Guid(hash.AsSpan(0, 16));
    }
}
