using System.ComponentModel;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InventoryManager.Mcp;

/// <summary>Read-only tools over the inventory tree.</summary>
[McpServerToolType]
public sealed class InventoryTreeTools
{
    private readonly ITreeQueryService _tree;
    private readonly IInventoryWorkspace _workspace;
    private readonly ToolExecutor _executor;
    private readonly McpHostOptions _options;
    private readonly IDatabaseProfileService? _profiles;

    public InventoryTreeTools(
        ITreeQueryService tree,
        IInventoryWorkspace workspace,
        ToolExecutor executor,
        McpHostOptions options,
        IDatabaseProfileService? profiles = null)
    {
        _tree = tree;
        _workspace = workspace;
        _executor = executor;
        _options = options;
        _profiles = profiles;
    }

    [McpServerTool(Name = "get_workspace", ReadOnly = true, Idempotent = true)]
    [Description("Describe the database this server is serving: the file name, whether writes are allowed, " +
                 "the application version, the applied migrations, and the default inventory profile key. " +
                 "The full path is never returned.")]
    public Task<CallToolResult> GetWorkspaceAsync(CancellationToken cancellationToken) =>
        _executor.ReadAsync(async token =>
        {
            IReadOnlyList<string> migrations = await _workspace.GetAppliedMigrationsAsync(token);
            string defaultProfileKey = _profiles is null
                ? BuiltInTypes.DefaultProfileKey
                : await _profiles.GetDefaultProfileKeyAsync(token);

            return new WorkspaceInfo(
                GetDatabaseFileName(),
                _options.ReadOnly,
                McpHostFactory.AppVersion,
                migrations,
                defaultProfileKey);
        }, cancellationToken);

    [McpServerTool(Name = "list_children", ReadOnly = true, Idempotent = true)]
    [Description("List the direct children of a container. Containers come first, each group sorted by " +
                 "name. Returns item quantity and dates where they apply, and for containers includes " +
                 "totalItemCount and totalItemQuantity (recursive ordinary inventory items across the " +
                 "container and sub-containers, excluding Note/List/Attachment items).")]
    public Task<CallToolResult> ListChildrenAsync(
        [Description("The container id (GUID). Root's id is included in the list returned by " +
                     "list_container_choices.")]
        Guid containerId,
        CancellationToken cancellationToken) =>
        _executor.ReadAsync(
            token => _tree.GetChildrenAsync(containerId, token),
            cancellationToken);

    [McpServerTool(Name = "get_node", ReadOnly = true, Idempotent = true)]
    [Description("Get one node (container or item) with its type, parent, child count, core attributes, " +
                 "and configurable field values. For a container it also includes totalItemCount and " +
                 "totalItemQuantity (recursive ordinary inventory items across the container and " +
                 "sub-containers, excluding Note/List/Attachment items). For a Note item it returns the " +
                 "note text, for a List item its checklist entries in order, and for an Attachment item " +
                 "its metadata (name, type, size, SHA-256). Attachment bytes and paths are never returned.")]
    public Task<CallToolResult> GetNodeAsync(
        [Description("The container or item id (GUID).")] Guid nodeId,
        CancellationToken cancellationToken) =>
        _executor.ReadAsync(async token =>
            await _tree.GetNodeAsync(nodeId, token)
            ?? throw new ToolFailureException(ToolErrorCodes.NotFound, "The node was not found."),
            cancellationToken);

    [McpServerTool(Name = "get_path", ReadOnly = true, Idempotent = true)]
    [Description("Get the container chain that leads to a node, from Root down to its parent. Use it to " +
                 "explain where an item is stored.")]
    public Task<CallToolResult> GetPathAsync(
        [Description("The container or item id (GUID).")] Guid nodeId,
        CancellationToken cancellationToken) =>
        _executor.ReadAsync(
            token => _tree.GetPathAsync(nodeId, token),
            cancellationToken);

    [McpServerTool(Name = "search", ReadOnly = true, Idempotent = true)]
    [Description("Search node names, type names, the text of Note and List items, and node ids " +
                 "case-insensitively. A node id matches exactly when the query is a complete GUID, or by " +
                 "prefix when the query is at least 8 hex digits (dashes allowed, case-insensitive). The " +
                 "result contains every match plus its ancestor containers; matchIds identifies the actual " +
                 "matches on this page so ancestors are not mistaken for hits, and totalMatches is the full " +
                 "match count. The query must contain at least 2 characters. Results are paginated: pass " +
                 "limit (default 50, capped at 200) and offset, and check truncated before asking for " +
                 "another page.")]
    public Task<CallToolResult> SearchAsync(
        [Description("Text to find in node or type names, Note and List text, or a node id: a complete " +
                     "GUID, or a hex prefix of at least 8 hex digits (dashes allowed). At least 2 " +
                     "characters; case-insensitive.")]
        string query,
        [Description("Maximum results to return. Defaults to 50; values above 200 are capped.")]
        int limit = ToolLimits.DefaultSearchLimit,
        [Description("Number of ordered results to skip.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        _executor.ReadAsync(async token =>
        {
            string term = (query ?? string.Empty).Trim();

            if (term.Length < ToolLimits.MinSearchQueryLength)
            {
                throw new ToolFailureException(
                    ToolErrorCodes.InvalidRequest,
                    $"query must contain at least {ToolLimits.MinSearchQueryLength} characters.");
            }

            (int pageSize, int skip) = ToolLimits.Page(limit, offset, ToolLimits.MaxSearchLimit);

            InventorySearchResult result = await _tree.SearchAsync(term, token);
            List<NodeSummary> nodes = result.Nodes.Skip(skip).Take(pageSize).ToList();

            // Only ids on this page: returning the full match set alongside a
            // truncated node list would leak an unbounded result through matchIds.
            HashSet<Guid> pageIds = nodes.Select(node => node.Id).ToHashSet();
            List<Guid> matchIds = result.MatchIds.Where(pageIds.Contains).ToList();

            return new SearchToolResult(
                nodes,
                matchIds,
                result.MatchIds.Count,
                skip,
                pageSize,
                skip + nodes.Count < result.Nodes.Count);
        }, cancellationToken);

    [McpServerTool(Name = "list_container_choices", ReadOnly = true, Idempotent = true)]
    [Description("List containers as a flat choice, including Root. Use it to find a parent id; Root is " +
                 "never a valid parent. Results are paginated: pass limit (default 200, capped at 1000) and " +
                 "offset, and check truncated before asking for another page.")]
    public Task<CallToolResult> ListContainerChoicesAsync(
        [Description("Maximum choices to return. Defaults to 200; values above 1000 are capped.")]
        int limit = ToolLimits.DefaultChoicePageSize,
        [Description("Number of ordered choices to skip.")] int offset = 0,
        CancellationToken cancellationToken = default) =>
        _executor.ReadAsync(async token =>
        {
            (int pageSize, int skip) = ToolLimits.Page(limit, offset, ToolLimits.MaxChoicePageSize);

            IReadOnlyList<ContainerChoice> choices = await _tree.GetContainerChoicesAsync(token);
            List<ContainerChoice> page = choices.Skip(skip).Take(pageSize).ToList();

            return new ContainerChoicePage(
                page,
                skip,
                pageSize,
                skip + page.Count < choices.Count);
        }, cancellationToken);

    [McpServerTool(Name = "get_subtree_summary", ReadOnly = true, Idempotent = true)]
    [Description("Count the containers and items in a container's subtree. Direct counts describe what " +
                 "would move to Unallocated if the container were deleted and its children kept.")]
    public Task<CallToolResult> GetSubtreeSummaryAsync(
        [Description("The container id (GUID).")] Guid containerId,
        CancellationToken cancellationToken) =>
        _executor.ReadAsync(
            token => _tree.GetSubtreeSummaryAsync(containerId, token),
            cancellationToken);

    private string GetDatabaseFileName()
    {
        string path = _workspace.CurrentDatabasePath ?? string.Empty;

        return path.Length == 0 ? string.Empty : Path.GetFileName(path);
    }
}
