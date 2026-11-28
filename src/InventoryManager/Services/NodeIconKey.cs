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
    private static readonly IReadOnlyDictionary<string, string> ContainerIconAliases =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["Storage Room"] = "room",
        };

    private static readonly IReadOnlyDictionary<string, string> ReservedItemIcons =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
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
        if (id == ReservedContainers.RootId)
        {
            return "root";
        }

        if (id == ReservedContainers.UnallocatedId)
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

            if (ContainerIconAliases.TryGetValue(name, out string? containerIcon))
            {
                return containerIcon;
            }
        }

        if (kind == NodeKind.Item)
        {
            string? configuredItemIcon = catalog.GetDefaultItemIconKey(name);
            if (catalog.IsKnownIconKey(configuredItemIcon))
            {
                return configuredItemIcon!;
            }

            if (ReservedItemIcons.TryGetValue(name, out string? itemIcon))
            {
                return itemIcon;
            }
        }

        return KeywordFallback(kind, name);
    }

    private static string KeywordFallback(NodeKind kind, string name)
    {
        if (Contains(name, "group"))
        {
            return "group";
        }

        if (Contains(name, "water"))
        {
            return "drop";
        }

        if (Contains(name, "medical") || Contains(name, "first aid") || Contains(name, "first-aid"))
        {
            return "first-aid";
        }

        if (Contains(name, "tool"))
        {
            return "wrench";
        }

        if (Contains(name, "flight case") || Contains(name, "pelican"))
        {
            return "flight-case";
        }

        if (Contains(name, "softbox") || Contains(name, "reflector"))
        {
            return "softbox";
        }

        if (Contains(name, "studio light"))
        {
            return "studio-light";
        }

        if (Contains(name, "light"))
        {
            return "bulb";
        }

        if (Contains(name, "battery") || Contains(name, "power") || Contains(name, "solar"))
        {
            return "battery";
        }

        if (Contains(name, "camera bag") || Contains(name, "camera backpack"))
        {
            return "camera-bag";
        }

        if (Contains(name, "bag") || Contains(name, "backpack"))
        {
            return "bag";
        }

        if (Contains(name, "embargo safe") || Contains(name, "embargo cabinet") || Contains(name, "embargo locker"))
        {
            return "embargo-safe";
        }

        if (Contains(name, "embargo"))
        {
            return "embargo-seal";
        }

        if (Contains(name, "dispatch bay") || Contains(name, "returns bay"))
        {
            return "dispatch-bay";
        }

        if (Contains(name, "shipping label") || Contains(name, "waybill") || Contains(name, "return carton"))
        {
            return "shipping-label";
        }

        if (Contains(name, "forwarding") || Contains(name, "press parcel"))
        {
            return "forward-parcel";
        }

        if (Contains(name, "review desk") || Contains(name, "shoot bay"))
        {
            return "review-desk";
        }

        if (Contains(name, "retail box") || Contains(name, "original packaging") || Contains(name, "packaging rack"))
        {
            return "packaging-box";
        }

        if (Contains(name, "giveaway") || Contains(name, "reader prize"))
        {
            return "trophy-prize";
        }

        if (Contains(name, "benchmark"))
        {
            return "benchmark-scale";
        }

        if (Contains(name, "loaner") || Contains(name, "review unit"))
        {
            return "review-unit";
        }

        if (Contains(name, "dry cabinet") || Contains(name, "humidity"))
        {
            return "dry-cabinet";
        }

        if (Contains(name, "box") || Contains(name, "crate") || Contains(name, "bin"))
        {
            return "box";
        }

        if (Contains(name, "jar") || Contains(name, "canister") || Contains(name, "tub"))
        {
            return "jar";
        }

        if (Contains(name, "tent") || Contains(name, "shelter"))
        {
            return "tent";
        }

        if (Contains(name, "memory card") || Contains(name, "sd card") || Contains(name, "cfexpress"))
        {
            return "memory-card";
        }

        if (Contains(name, "lens filter") || Contains(name, "camera filter"))
        {
            return "camera-filter";
        }

        if (Contains(name, "tripod") || Contains(name, "monopod"))
        {
            return "tripod";
        }

        if (Contains(name, "gimbal"))
        {
            return "gimbal";
        }

        if (Contains(name, "microphone") || Contains(name, "lavalier"))
        {
            return "microphone";
        }

        if (Contains(name, "drone") || Contains(name, "quadcopter"))
        {
            return "drone";
        }

        if (Contains(name, "field monitor") || Contains(name, "video monitor") ||
            Contains(name, "director monitor") || Contains(name, "camera monitor"))
        {
            return "field-monitor";
        }

        if (Contains(name, "lens"))
        {
            return "camera-lens";
        }

        if (Contains(name, "camera"))
        {
            return "camera-body";
        }

        if (Contains(name, "vehicle") || Contains(name, "car"))
        {
            return "vehicle";
        }

        if (Contains(name, "snack") || Contains(name, "cookie"))
        {
            return "cookie";
        }

        if (Contains(name, "bak"))
        {
            return "bowl";
        }

        if (Contains(name, "pet") || Contains(name, "paw"))
        {
            return "paw";
        }

        if (Contains(name, "frozen") || Contains(name, "freez"))
        {
            return "snowflake";
        }

        if (Contains(name, "drink") || Contains(name, "beverage") || Contains(name, "bottle") ||
            Contains(name, "condiment") || Contains(name, "spice") || Contains(name, "baby"))
        {
            return "bottle";
        }

        if (Contains(name, "flame") || Contains(name, "fire") || Contains(name, "heat") ||
            Contains(name, "cook"))
        {
            return "flame";
        }

        if (Contains(name, "food") || Contains(name, "can"))
        {
            return "can";
        }

        if (Contains(name, "fridge") || Contains(name, "freezer"))
        {
            return "fridge";
        }

        if (Contains(name, "shelf") || Contains(name, "rack"))
        {
            return "shelf";
        }

        if (Contains(name, "basket"))
        {
            return "basket";
        }

        return kind == NodeKind.Container ? "box" : "package";
    }

    private static bool Contains(string name, string keyword) =>
        name.Contains(keyword, StringComparison.OrdinalIgnoreCase);
}
