using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Shared container subtree traversal queries.
/// </summary>
internal static class ContainerSubtreeQueries
{
    public static async Task<List<Guid>> CollectSubtreeIdsAsync(
        InventoryDbContext context,
        Guid rootId,
        CancellationToken cancellationToken)
    {
        List<Guid> ids = [rootId];
        HashSet<Guid> seen = [rootId];

        for (int index = 0; index < ids.Count; index++)
        {
            Guid current = ids[index];
            List<Guid> children = await context.Containers
                .AsNoTracking()
                .Where(container => container.ParentContainerId == current)
                .Select(container => container.Id)
                .ToListAsync(cancellationToken);

            foreach (Guid child in children)
            {
                if (seen.Add(child))
                {
                    ids.Add(child);
                }
            }
        }

        return ids;
    }
}
