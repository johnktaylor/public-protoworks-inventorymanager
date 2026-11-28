using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace InventoryManager.Data.Services;

/// <summary>
/// Reads one branch at a time. Children are loaded per expanded node and each
/// container carries a direct child count, so the overview never needs the whole
/// inventory in memory.
/// </summary>
public sealed class TreeQueryService : ITreeQueryService
{
    /// <summary>
    /// Shorter runs of hex digits stay a text search, so a two- or
    /// three-character query is never mistaken for the start of an id.
    /// </summary>
    private const int MinimumIdPrefixHexDigits = 8;

    /// <summary>Upper bound on the nodes one id prefix can add to a result.</summary>
    private const int MaxIdPrefixMatches = 1000;

    /// <summary>
    /// Longest search term the query accepts. A longer term is a mistake or an
    /// attempt to push a huge parameter into SQLite, so it matches nothing rather
    /// than being sent to the database; no inventory name, type, note, or id is
    /// anywhere near this long.
    /// </summary>
    private const int MaxSearchTermLength = 256;

    private readonly IDbContextFactory<InventoryDbContext> _contextFactory;

    public TreeQueryService(IDbContextFactory<InventoryDbContext> contextFactory)
    {
        _contextFactory = contextFactory;
    }

    public async Task<IReadOnlyList<NodeSummary>> GetChildrenAsync(
        Guid parentContainerId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        bool parentExists = await context.Containers
            .AsNoTracking()
            .AnyAsync(container => container.Id == parentContainerId, cancellationToken);

        if (!parentExists)
        {
            throw new InventoryRuleException("The container was not found.");
        }

        var containerRows = await context.Containers
            .AsNoTracking()
            .Where(container => container.ParentContainerId == parentContainerId)
            .Select(container => new
            {
                container.Id,
                container.Name,
                container.ContainerTypeId,
                TypeName = container.ContainerType!.Name,
                TypeIconKey = container.ContainerType.IconKey,
                IsSystem = container.ContainerType.IsSystem,
                ChildCount =
                    context.Containers.Count(child => child.ParentContainerId == container.Id) +
                    context.Items.Count(item => item.ContainerId == container.Id),
            })
            .ToListAsync(cancellationToken);

        var itemRows = await context.Items
            .AsNoTracking()
            .Where(item => item.ContainerId == parentContainerId)
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.ItemTypeId,
                TypeName = item.ItemType!.Name,
                TypeIconKey = item.ItemType.IconKey,
                item.ItemType.Kind,
                item.Quantity,
                item.MinimumQuantity,
                item.ExpiryDate,
                item.MaintenanceDate,
            })
            .ToListAsync(cancellationToken);

        List<NodeSummary> containerChildren = containerRows
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .Select(row => new NodeSummary(
                row.Id,
                NodeKind.Container,
                row.Name,
                row.ContainerTypeId,
                row.TypeName,
                row.ChildCount,
                row.IsSystem,
                ParentContainerId: parentContainerId,
                TypeIconKey: row.TypeIconKey))
            .ToList();

        List<NodeSummary> itemChildren = itemRows
            .OrderBy(row => row.Name, StringComparer.OrdinalIgnoreCase)
            .Select(row => new NodeSummary(
                row.Id,
                NodeKind.Item,
                row.Name,
                row.ItemTypeId,
                row.TypeName,
                ChildCount: 0,
                IsSystem: false,
                row.Quantity,
                row.ExpiryDate,
                row.MaintenanceDate,
                ParentContainerId: parentContainerId,
                TypeIconKey: row.TypeIconKey,
                ItemKind: row.Kind,
                MinimumQuantity: ItemKindRules.IsContent(row.Kind) ? null : row.MinimumQuantity))
            .ToList();

        containerChildren.AddRange(itemChildren);
        return containerChildren;
    }

    public async Task<IReadOnlyList<ContainerPathNode>> GetAncestorsAsync(
        Guid containerId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);
        List<ContainerPathNode> chain = await GetContainerChainAsync(context, containerId, cancellationToken);
        chain.RemoveAt(chain.Count - 1);
        return chain;
    }

    public async Task<IReadOnlyList<ContainerPathNode>> GetPathAsync(
        Guid nodeId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        Guid? itemContainerId = await context.Items
            .AsNoTracking()
            .Where(item => item.Id == nodeId)
            .Select(item => (Guid?)item.ContainerId)
            .FirstOrDefaultAsync(cancellationToken);

        if (itemContainerId is not null)
        {
            // The chain includes the item's containing container.
            return await GetContainerChainAsync(context, itemContainerId.Value, cancellationToken);
        }

        bool containerExists = await context.Containers
            .AsNoTracking()
            .AnyAsync(container => container.Id == nodeId, cancellationToken);

        if (!containerExists)
        {
            throw new InventoryRuleException("The node was not found.");
        }

        List<ContainerPathNode> chain = await GetContainerChainAsync(context, nodeId, cancellationToken);
        chain.RemoveAt(chain.Count - 1);
        return chain;
    }

    public async Task<NodeDetails?> GetNodeAsync(Guid nodeId, CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var container = await context.Containers
        .AsNoTracking()
        .Where(node => node.Id == nodeId)
        .Select(node => new
        {
            node.Id,
            node.Name,
            node.ContainerTypeId,
            TypeName = node.ContainerType!.Name,
            TypeIconKey = node.ContainerType.IconKey,
            node.ParentContainerId,
            IsSystem = node.ContainerType.IsSystem,
            node.CreatedAt,
            node.UpdatedAt,
        })
        .FirstOrDefaultAsync(cancellationToken);

        if (container is not null)
        {
            int childCount =
                await context.Containers.CountAsync(node => node.ParentContainerId == nodeId, cancellationToken) +
                await context.Items.CountAsync(node => node.ContainerId == nodeId, cancellationToken);

            List<FieldValueView> fieldValues = await context.ContainerFieldValues
                .AsNoTracking()
                .Where(value => value.ContainerId == nodeId)
                .OrderBy(value => value.FieldDefinition!.DisplayOrder)
                .ThenBy(value => value.FieldDefinition!.Name)
                .Select(value => new FieldValueView(
                    value.FieldDefinitionId,
                    value.FieldDefinition!.Name,
                    value.FieldDefinition.FieldType,
                    value.FieldDefinition.IsRequired,
                    value.NumberValue,
                    value.TextValue))
                .ToListAsync(cancellationToken);

            return new NodeDetails(
                container.Id,
                NodeKind.Container,
                container.Name,
                container.ContainerTypeId,
                container.TypeName,
                container.ParentContainerId,
                container.IsSystem,
                childCount,
                Quantity: null,
                ExpiryDate: null,
                MaintenanceDate: null,
                container.CreatedAt,
                container.UpdatedAt,
                fieldValues,
                container.TypeIconKey);
        }

        var item = await context.Items
            .AsNoTracking()
            .Where(node => node.Id == nodeId)
            .Select(node => new
            {
                node.Id,
                node.Name,
                node.ItemTypeId,
                TypeName = node.ItemType!.Name,
                TypeIconKey = node.ItemType.IconKey,
                Kind = node.ItemType.Kind,
                node.ContainerId,
                node.Quantity,
                node.MinimumQuantity,
                node.ExpiryDate,
                node.MaintenanceDate,
                node.CreatedAt,
                node.UpdatedAt,
            })
            .FirstOrDefaultAsync(cancellationToken);

        if (item is null)
        {
            return null;
        }

        List<FieldValueView> itemFieldValues = await context.ItemFieldValues
            .AsNoTracking()
            .Where(value => value.ItemId == nodeId)
            .OrderBy(value => value.FieldDefinition!.DisplayOrder)
            .ThenBy(value => value.FieldDefinition!.Name)
            .Select(value => new FieldValueView(
                value.FieldDefinitionId,
                value.FieldDefinition!.Name,
                value.FieldDefinition.FieldType,
                value.FieldDefinition.IsRequired,
                value.NumberValue,
                value.TextValue))
            .ToListAsync(cancellationToken);

        string? noteText = null;
        IReadOnlyList<ItemListEntryView>? listEntries = null;
        ItemAttachmentView? attachment = null;

        if (item.Kind == ItemKind.Note)
        {
            noteText = await context.ItemNotes
                .AsNoTracking()
                .Where(note => note.ItemId == nodeId)
                .Select(note => note.Text)
                .FirstOrDefaultAsync(cancellationToken);
        }
        else if (item.Kind == ItemKind.List)
        {
            listEntries = await context.ItemListEntries
                .AsNoTracking()
                .Where(entry => entry.ItemId == nodeId)
                .OrderBy(entry => entry.DisplayOrder)
                .ThenBy(entry => entry.Id)
                .Select(entry => new ItemListEntryView(
                    entry.Id,
                    entry.Text,
                    entry.IsChecked,
                    entry.DisplayOrder))
                .ToListAsync(cancellationToken);
        }
        else if (item.Kind == ItemKind.Attachment)
        {
            attachment = await context.ItemAttachments
                .AsNoTracking()
                .Where(row => row.ItemId == nodeId)
                .Select(row => new ItemAttachmentView(
                    row.ItemId,
                    item.ContainerId,
                    row.FileName,
                    row.ContentType,
                    row.Length,
                    row.Sha256,
                    row.CreatedAt))
                .FirstOrDefaultAsync(cancellationToken);
        }

        return new NodeDetails(
            item.Id,
            NodeKind.Item,
            item.Name,
            item.ItemTypeId,
            item.TypeName,
            item.ContainerId,
            IsSystem: false,
            ChildCount: 0,
            item.Quantity,
            item.ExpiryDate,
            item.MaintenanceDate,
            item.CreatedAt,
            item.UpdatedAt,
            itemFieldValues,
            item.TypeIconKey,
            item.Kind,
            noteText,
            listEntries,
            attachment,
            MinimumQuantity: ItemKindRules.IsContent(item.Kind) ? null : item.MinimumQuantity);
    }

    public async Task<IReadOnlyList<ContainerChoice>> GetContainerChoicesAsync(
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        var rows = await context.Containers
            .AsNoTracking()
            .OrderBy(container => container.Name)
            .ThenBy(container => container.Id)
            .Select(container => new
            {
                container.Id,
                container.Name,
                container.ParentContainerId,
                TypeName = container.ContainerType!.Name,
                IsSystem = container.ContainerType.IsSystem,
            })
            .ToListAsync(cancellationToken);

        return rows
            .Select(row => new ContainerChoice(
                row.Id,
                row.Name,
                row.ParentContainerId,
                row.TypeName,
                row.IsSystem))
            .ToList();
    }

    public async Task<SubtreeSummary> GetSubtreeSummaryAsync(
        Guid containerId,
        CancellationToken cancellationToken = default)
    {
        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        bool exists = await context.Containers
            .AsNoTracking()
            .AnyAsync(container => container.Id == containerId, cancellationToken);

        if (!exists)
        {
            throw new InventoryRuleException("The container was not found.");
        }

        int directContainers = await context.Containers
            .AsNoTracking()
            .CountAsync(container => container.ParentContainerId == containerId, cancellationToken);
        int directItems = await context.Items
            .AsNoTracking()
            .CountAsync(item => item.ContainerId == containerId, cancellationToken);

        List<Guid> subtreeIds = await CollectSubtreeIdsAsync(context, containerId, cancellationToken);
        int itemCount = await context.Items
            .AsNoTracking()
            .CountAsync(item => subtreeIds.Contains(item.ContainerId), cancellationToken);

        return new SubtreeSummary(subtreeIds.Count, itemCount, directContainers, directItems);
    }

    private static async Task<List<Guid>> CollectSubtreeIdsAsync(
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

    public async Task<InventorySearchResult> SearchAsync(
        string query,
        CancellationToken cancellationToken = default)
    {
        string term = FoldAsciiCase(query?.Trim() ?? string.Empty);

        if (term.Length == 0 || term.Length > MaxSearchTermLength)
        {
            return new InventorySearchResult([], new HashSet<Guid>());
        }

        await using InventoryDbContext context = await _contextFactory.CreateDbContextAsync(cancellationToken);

        List<Guid> idMatches = await FindIdMatchesAsync(context, term, cancellationToken);

        var matchingContainers = await context.Containers
            .AsNoTracking()
            .Where(container =>
                container.Name.ToLower().Contains(term) ||
                container.ContainerType!.Name.ToLower().Contains(term) ||
                idMatches.Contains(container.Id))
            .Select(container => new { container.Id })
            .ToListAsync(cancellationToken);

        var matchingItems = await context.Items
            .AsNoTracking()
            .Where(item =>
                item.Name.ToLower().Contains(term) ||
                item.ItemType!.Name.ToLower().Contains(term) ||
                context.ItemNotes.Any(note =>
                    note.ItemId == item.Id &&
                    note.Text != null &&
                    note.Text.ToLower().Contains(term)) ||
                context.ItemListEntries.Any(entry =>
                    entry.ItemId == item.Id &&
                    entry.Text.ToLower().Contains(term)) ||
                idMatches.Contains(item.Id))
            .Select(item => new
            {
                item.Id,
                item.Name,
                item.ItemTypeId,
                TypeName = item.ItemType!.Name,
                TypeIconKey = item.ItemType.IconKey,
                item.ItemType.Kind,
                item.ContainerId,
                item.Quantity,
                item.MinimumQuantity,
                item.ExpiryDate,
                item.MaintenanceDate,
            })
            .ToListAsync(cancellationToken);

        // Ancestors need the container parent chain; one projection is cheaper
        // and simpler than one query per level.
        var allContainers = await context.Containers
            .AsNoTracking()
            .Select(container => new
            {
                container.Id,
                container.Name,
                container.ContainerTypeId,
                TypeName = container.ContainerType!.Name,
                TypeIconKey = container.ContainerType.IconKey,
                IsSystem = container.ContainerType.IsSystem,
                container.ParentContainerId,
            })
            .ToListAsync(cancellationToken);

        Dictionary<Guid, SearchContainer> containersById = allContainers
            .Select(container => new SearchContainer(
                container.Id,
                container.Name,
                container.ContainerTypeId,
                container.TypeName,
                container.TypeIconKey,
                container.IsSystem,
                container.ParentContainerId))
            .ToDictionary(container => container.Id);

        HashSet<Guid> matchIds = [];
        HashSet<Guid> includedContainers = [];

        foreach (var container in matchingContainers)
        {
            matchIds.Add(container.Id);
            AddContainerAndAncestors(container.Id);
        }

        foreach (var item in matchingItems)
        {
            matchIds.Add(item.Id);
            AddContainerAndAncestors(item.ContainerId);
        }

        List<NodeSummary> nodes = [];

        foreach (SearchContainer container in allContainers
                     .Select(row => containersById[row.Id])
                     .Where(container => includedContainers.Contains(container.Id))
                     .OrderBy(container => container.ParentContainerId is null ? 0 : 1)
                     .ThenBy(container => container.ParentContainerId)
                     .ThenBy(container => container.Name, StringComparer.OrdinalIgnoreCase))
        {
            nodes.Add(new NodeSummary(
                container.Id,
                NodeKind.Container,
                container.Name,
                container.ContainerTypeId,
                container.TypeName,
                ChildCount: 0,
                container.IsSystem,
                ParentContainerId: container.ParentContainerId,
                TypeIconKey: container.TypeIconKey));
        }

        foreach (var item in matchingItems
                     .OrderBy(item => item.ContainerId)
                     .ThenBy(item => item.Name, StringComparer.OrdinalIgnoreCase))
        {
            nodes.Add(new NodeSummary(
                item.Id,
                NodeKind.Item,
                item.Name,
                item.ItemTypeId,
                item.TypeName,
                ChildCount: 0,
                IsSystem: false,
                item.Quantity,
                item.ExpiryDate,
                item.MaintenanceDate,
                item.ContainerId,
                item.TypeIconKey,
                item.Kind,
                MinimumQuantity: ItemKindRules.IsContent(item.Kind) ? null : item.MinimumQuantity));
        }

        return new InventorySearchResult(nodes, matchIds);

        void AddContainerAndAncestors(Guid containerId)
        {
            Guid current = containerId;
            HashSet<Guid> visited = [];

            while (visited.Add(current) && containersById.TryGetValue(current, out SearchContainer? container))
            {
                includedContainers.Add(current);

                if (container.ParentContainerId is not Guid parentId)
                {
                    break;
                }

                current = parentId;
            }
        }
    }

    /// <summary>
    /// Resolves the nodes whose id matches the query. A complete GUID matches that
    /// node exactly; otherwise a query made only of hex digits and hyphens, with
    /// at least <see cref="MinimumIdPrefixHexDigits"/> hex digits, is treated as
    /// the start of an id.
    /// </summary>
    /// <remarks>
    /// SQLite stores EF Core GUIDs as upper-case TEXT with the canonical 8-4-4-4-12
    /// dashes, and EF Core cannot translate a prefix comparison over a Guid column.
    /// The prefix candidates therefore come from one parameterised raw query inside
    /// the data layer. Both sides have their dashes removed first, so an undashed
    /// prefix or one with dashes in noncanonical positions still matches. The
    /// values travel as parameters, never as SQL text, and the result is capped so
    /// a broad prefix cannot return the whole inventory.
    /// </remarks>
    private static async Task<List<Guid>> FindIdMatchesAsync(
        InventoryDbContext context,
        string term,
        CancellationToken cancellationToken)
    {
        if (Guid.TryParse(term, out Guid exactId))
        {
            return [exactId];
        }

        if (!IsIdPrefix(term))
        {
            return [];
        }

        const string IdPrefixSql = """
            SELECT "Id" AS "Value" FROM "Containers" WHERE replace(upper("Id"), '-', '') LIKE @prefix
            UNION ALL
            SELECT "Id" AS "Value" FROM "Items" WHERE replace(upper("Id"), '-', '') LIKE @prefix
            LIMIT @limit;
            """;

        string dashesRemoved = term.Replace("-", string.Empty, StringComparison.Ordinal);

        return await context.Database
            .SqlQueryRaw<Guid>(
                IdPrefixSql,
                new SqliteParameter("@prefix", dashesRemoved.ToUpperInvariant() + "%"),
                new SqliteParameter("@limit", MaxIdPrefixMatches))
            .ToListAsync(cancellationToken);
    }

    /// <summary>
    /// Lower-cases ASCII A-Z only, the way SQLite's <c>lower()</c> folds the
    /// stored names, type names, and content. A Unicode-aware fold would turn
    /// "Äpfel" into "äpfel" and stop matching the stored "Äpfel", because the
    /// database leaves non-ASCII letters alone. Search is therefore
    /// case-insensitive for ASCII text, which is what the user guide promises.
    /// </summary>
    private static string FoldAsciiCase(string value)
    {
        char[] characters = value.ToCharArray();
        bool changed = false;

        for (int index = 0; index < characters.Length; index++)
        {
            char character = characters[index];

            if (character is >= 'A' and <= 'Z')
            {
                characters[index] = (char)(character + ('a' - 'A'));
                changed = true;
            }
        }

        return changed ? new string(characters) : value;
    }

    /// <summary>
    /// True when the query can only be the start of an id. A shorter term, or one
    /// with any other character, stays a text search so an ordinary name is never
    /// mistaken for an id.
    /// </summary>
    private static bool IsIdPrefix(string term)
    {
        int hexDigits = 0;

        foreach (char character in term)
        {
            if (character == '-')
            {
                continue;
            }

            if (!char.IsAsciiHexDigit(character))
            {
                return false;
            }

            hexDigits++;
        }

        return hexDigits >= MinimumIdPrefixHexDigits;
    }

    /// <summary>
    /// One recursive CTE returns the whole chain from Root down to the requested
    /// container, including that container. SQLite cannot use a normal LINQ join
    /// recursively, so this is one of the deliberately raw, parameterised
    /// queries in the data layer.
    /// </summary>
    private static async Task<List<ContainerPathNode>> GetContainerChainAsync(
        InventoryDbContext context,
        Guid containerId,
        CancellationToken cancellationToken)
    {
        const string Sql = """
            WITH RECURSIVE Chain(Id, Name, ContainerTypeId, TypeName, IsSystem, ParentContainerId, Depth) AS (
                SELECT c.Id, c.Name, c.ContainerTypeId, ct.Name, ct.IsSystem, c.ParentContainerId, 0
                FROM Containers AS c
                JOIN ContainerTypes AS ct ON ct.Id = c.ContainerTypeId
                WHERE c.Id = @id
                UNION
                SELECT p.Id, p.Name, p.ContainerTypeId, pt.Name, pt.IsSystem, p.ParentContainerId, Chain.Depth + 1
                FROM Containers AS p
                JOIN ContainerTypes AS pt ON pt.Id = p.ContainerTypeId
                JOIN Chain ON p.Id = Chain.ParentContainerId
                WHERE Chain.Depth < 1000
            )
            SELECT Id, Name, ContainerTypeId, TypeName, IsSystem, ParentContainerId, Depth
            FROM Chain
            ORDER BY Depth DESC;
            """;

        List<ChainRow> rows = await context.Database
            .SqlQueryRaw<ChainRow>(Sql, new SqliteParameter("@id", containerId))
            .ToListAsync(cancellationToken);

        if (rows.Count == 0 || rows[^1].Id != containerId)
        {
            throw new InventoryRuleException("The container was not found.");
        }

        HashSet<Guid> visited = [];

        foreach (ChainRow row in rows)
        {
            if (!visited.Add(row.Id))
            {
                throw new InventoryRuleException("The tree contains a cycle.");
            }
        }

        if (rows[0].ParentContainerId is not null)
        {
            throw new InventoryRuleException("The tree is not connected to Root.");
        }

        return rows
            .Select(row => new ContainerPathNode(
                row.Id,
                row.Name,
                row.ContainerTypeId,
                row.TypeName,
                row.IsSystem))
            .ToList();
    }

    private sealed class ChainRow
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = string.Empty;

        public Guid ContainerTypeId { get; set; }

        public string TypeName { get; set; } = string.Empty;

        public bool IsSystem { get; set; }

        public Guid? ParentContainerId { get; set; }

        public int Depth { get; set; }
    }

    private sealed record SearchContainer(
        Guid Id,
        string Name,
        Guid ContainerTypeId,
        string TypeName,
        string? TypeIconKey,
        bool IsSystem,
        Guid? ParentContainerId);
}
