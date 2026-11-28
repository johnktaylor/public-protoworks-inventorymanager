using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;

namespace InventoryManager.ViewModels;

/// <summary>
/// Turns the flat container list into path-labelled parent choices. Root is
/// never offered; editing a container also hides that container's subtree.
/// </summary>
public static class ParentOptionFactory
{
    public static IReadOnlyList<ParentOption> Build(
        IReadOnlyList<ContainerChoice> choices,
        Guid? excludeSubtreeOf = null)
    {
        Dictionary<Guid, ContainerChoice> byId = choices.ToDictionary(choice => choice.Id);
        HashSet<Guid> excluded = BuildExcludedSet(choices, excludeSubtreeOf);

        List<ParentOption> options = [];

        foreach (ContainerChoice choice in choices)
        {
            if (choice.Id == ReservedContainers.RootId || excluded.Contains(choice.Id))
            {
                continue;
            }

            options.Add(new ParentOption(
                choice.Id,
                BuildLabel(choice, byId),
                choice.ParentContainerId,
                choice.IsSystem));
        }

        return options
            .OrderBy(option => option.Label, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static HashSet<Guid> BuildExcludedSet(
        IReadOnlyList<ContainerChoice> choices,
        Guid? excludeSubtreeOf)
    {
        HashSet<Guid> excluded = [];

        if (excludeSubtreeOf is not Guid rootId)
        {
            return excluded;
        }

        excluded.Add(rootId);

        bool added;
        do
        {
            added = false;

            foreach (ContainerChoice choice in choices)
            {
                if (choice.ParentContainerId is Guid parentId &&
                    excluded.Contains(parentId) &&
                    excluded.Add(choice.Id))
                {
                    added = true;
                }
            }
        }
        while (added);

        return excluded;
    }

    private static string BuildLabel(
        ContainerChoice choice,
        IReadOnlyDictionary<Guid, ContainerChoice> byId)
    {
        List<string> names = [choice.Name];
        HashSet<Guid> seen = [choice.Id];
        Guid? parentId = choice.ParentContainerId;

        while (parentId is Guid id &&
               byId.TryGetValue(id, out ContainerChoice? parent) &&
               parent.Id != ReservedContainers.RootId &&
               seen.Add(parent.Id))
        {
            names.Add(parent.Name);
            parentId = parent.ParentContainerId;
        }

        names.Reverse();
        string label = string.Join(" / ", names);
        return choice.IsSystem ? $"{label} (system)" : label;
    }
}
