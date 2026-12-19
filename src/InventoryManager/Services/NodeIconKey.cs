using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.Services;

/// <summary>
/// Maps an inventory node's reserved id, stored type icon, type name, and kind
/// to a stable icon key. A stored key wins for ordinary nodes and the editable
/// main container; Root and Unallocated keep forced system icons. The view
/// resolves the key to a StreamGeometry resource, so this class has no Avalonia
/// dependency.
/// </summary>
public static class NodeIconKey
{
    private static readonly Dictionary<string, string> ReservedItemIcons =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["Note"] = "inbox",
            ["List"] = "basket",
            ["Attachment"] = "package",
        };

    public static string Resolve(
        NodeKind kind,
        string? typeName,
        Guid id,
        string? typeIconKey = null,
        IInventoryProfileCatalog? profileCatalog = null)
    {
        if (id == ReservedContainers.RootId || id == ReservedContainerTypes.RootId)
        {
            return "root";
        }

        if (id == ReservedContainers.UnallocatedId || id == ReservedContainerTypes.UnallocatedId)
        {
            return "inbox";
        }

        IInventoryProfileCatalog catalog = profileCatalog ?? InventoryProfileCatalog.BuiltIn;

        if (catalog.IsKnownIconKey(typeIconKey))
        {
            return typeIconKey!;
        }

        string name = typeName?.Trim() ?? string.Empty;

        if (kind == NodeKind.Container)
        {
            string? configuredContainerIcon = catalog.GetDefaultContainerIconKey(name);
            if (catalog.IsKnownIconKey(configuredContainerIcon))
            {
                return configuredContainerIcon!;
            }
        }

        if (kind == NodeKind.Item)
        {
            if (ReservedItemIcons.TryGetValue(name, out string? itemIcon))
            {
                return itemIcon;
            }

            string? configuredItemIcon = catalog.GetDefaultItemIconKey(name);
            if (catalog.IsKnownIconKey(configuredItemIcon))
            {
                return configuredItemIcon!;
            }
        }

        string? keywordIcon = catalog.ResolveKeywordIconKey(name);
        if (catalog.IsKnownIconKey(keywordIcon))
        {
            return keywordIcon!;
        }

        return kind == NodeKind.Container ? "box" : "package";
    }
}
