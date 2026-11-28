using System.ComponentModel;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InventoryManager.Mcp;

/// <summary>Additive write tools: create, edit, move, and duplicate.</summary>
[McpServerToolType]
public sealed class InventoryWriteTools
{
    private readonly IInventoryService _inventory;
    private readonly ITreeQueryService _tree;
    private readonly ToolExecutor _executor;

    public InventoryWriteTools(
        IInventoryService inventory,
        ITreeQueryService tree,
        ToolExecutor executor)
    {
        _inventory = inventory;
        _tree = tree;
        _executor = executor;
    }

    [McpServerTool(Name = "create_container", Destructive = false, Idempotent = false)]
    [Description("Create a container under a parent. Omit parentContainerId (or pass null) to place it in " +
                 "Unallocated. Container types come from list_container_types; a container type is never " +
                 "valid on an item.")]
    public Task<CallToolResult> CreateContainerAsync(
        [Description("The container to create. Field values must reference definitions of the chosen type.")]
        CreateContainerRequest request,
        CancellationToken cancellationToken) =>
        _executor.WriteAsync(async token =>
        {
            ToolLimits.RequireAtMost(
                request.FieldValues?.Count,
                ToolLimits.MaxFieldValues,
                "fieldValues");
            Guid id = await _inventory.CreateContainerAsync(request, token);
            return await LocationAsync(id, token);
        }, cancellationToken);

    [McpServerTool(Name = "create_item", Destructive = false, Idempotent = false)]
    [Description("Create an item, which is always a leaf. Omit containerId (or pass null) to place it in " +
                 "Unallocated. Item types come from list_item_types.")]
    public Task<CallToolResult> CreateItemAsync(
        [Description("The item to create. Quantity is required; dates are optional.")]
        CreateItemRequest request,
        CancellationToken cancellationToken) =>
        _executor.WriteAsync(async token =>
        {
            ToolLimits.RequireAtMost(
                request.FieldValues?.Count,
                ToolLimits.MaxFieldValues,
                "fieldValues");
            Guid id = await _inventory.CreateItemAsync(request, token);
            return await LocationAsync(id, token);
        }, cancellationToken);

    [McpServerTool(Name = "update_container", Destructive = false, Idempotent = true)]
    [Description("Rename, retype, move, or re-value a container. Omitted members keep their current " +
                 "value, so a rename preserves the type, parent, and field values. Only fieldValues " +
                 "entries replace values; others are kept unless listed in removeFieldDefinitionIds. " +
                 "Retyping with incompatible values requires confirmTypeChange=true. Pass expectedUpdatedAt " +
                 "from the get_node result to reject a stale edit. Notes, checklists, and attachments are " +
                 "ordinary child items and are edited through the item tools. Returns the updated node.")]
    public Task<CallToolResult> UpdateContainerAsync(
        [Description("The partial update. Omitted members are left unchanged.")]
        UpdateContainerToolRequest request,
        CancellationToken cancellationToken) =>
        _executor.WriteAsync(async token =>
        {
            RequireId(request.Id, "id");
            RequireBoundedCollections(request.FieldValues, request.RemoveFieldDefinitionIds, listEntries: null);

            NodeDetails current = await RequireNodeAsync(request.Id, token);
            if (current.Kind != NodeKind.Container)
            {
                throw UnsupportedNodeKind(current, "container");
            }

            Guid containerTypeId = request.ContainerTypeId ?? current.TypeId;
            IReadOnlyList<FieldValueInput> fieldValues = MergeFieldValues(
                current,
                containerTypeId,
                request.FieldValues,
                request.RemoveFieldDefinitionIds);

            await _inventory.UpdateContainerAsync(
                new UpdateContainerRequest(
                    current.Id,
                    request.Name ?? current.Name,
                    containerTypeId,
                    request.ParentContainerId,
                    fieldValues,
                    request.ConfirmTypeChange,
                    request.ExpectedUpdatedAt ?? current.UpdatedAt),
                token);

            return await RequireNodeAsync(current.Id, token);
        }, cancellationToken);

    [McpServerTool(Name = "update_item", Destructive = false, Idempotent = true)]
    [Description("Edit an item's name, type, container, quantity, dates, field values, and, for a Note or " +
                 "List item, its content. Omitted members keep their current value, so a rename preserves " +
                 "quantity, dates, field values, note text, and checklist entries. Only fieldValues entries " +
                 "replace values; others are kept unless listed in removeFieldDefinitionIds. A date is " +
                 "cleared with clearExpiryDate or clearMaintenanceDate. Note text and list entries follow " +
                 "null-keeps, supplied-replaces, empty-clears. Retyping with incompatible values requires " +
                 "confirmTypeChange=true. Pass expectedUpdatedAt from the get_node result to reject a stale " +
                 "edit. Returns the updated node.")]
    public Task<CallToolResult> UpdateItemAsync(
        [Description("The partial update. Omitted members are left unchanged.")]
        UpdateItemToolRequest request,
        CancellationToken cancellationToken) =>
        _executor.WriteAsync(async token =>
        {
            RequireId(request.Id, "id");
            RequireDateChangesAreConsistent(request);
            RequireBoundedCollections(request.FieldValues, request.RemoveFieldDefinitionIds, request.ListEntries);

            NodeDetails current = await RequireNodeAsync(request.Id, token);
            if (current.Kind != NodeKind.Item)
            {
                throw UnsupportedNodeKind(current, "item");
            }

            Guid itemTypeId = request.ItemTypeId ?? current.TypeId;
            IReadOnlyList<FieldValueInput> fieldValues = MergeFieldValues(
                current,
                itemTypeId,
                request.FieldValues,
                request.RemoveFieldDefinitionIds);

            await _inventory.UpdateItemAsync(
                new UpdateItemRequest(
                    current.Id,
                    request.Name ?? current.Name,
                    itemTypeId,
                    request.ContainerId ?? current.ParentContainerId ?? ReservedContainers.UnallocatedId,
                    request.Quantity ?? current.Quantity ?? 0,
                    request.ClearExpiryDate ? null : request.ExpiryDate ?? current.ExpiryDate,
                    request.ClearMaintenanceDate ? null : request.MaintenanceDate ?? current.MaintenanceDate,
                    fieldValues,
                    request.ConfirmTypeChange,
                    request.ExpectedUpdatedAt ?? current.UpdatedAt,
                    request.NoteText,
                    request.ListEntries),
                token);

            return await RequireNodeAsync(current.Id, token);
        }, cancellationToken);

    [McpServerTool(Name = "move_container", Destructive = false, Idempotent = true)]
    [Description("Move a container and its whole subtree to another container. Moving into itself or a " +
                 "descendant fails; moving to its current parent is a no-op.")]
    public Task<CallToolResult> MoveContainerAsync(
        [Description("The container to move (GUID).")] Guid containerId,
        [Description("The destination container (GUID). Root is not a valid destination.")]
        Guid newParentContainerId,
        CancellationToken cancellationToken) =>
        _executor.WriteAsync(async token =>
        {
            RequireId(containerId, "containerId");
            RequireId(newParentContainerId, "newParentContainerId");
            await _inventory.MoveContainerAsync(containerId, newParentContainerId, token);
            return await LocationAsync(containerId, token);
        }, cancellationToken);

    [McpServerTool(Name = "move_item", Destructive = false, Idempotent = true)]
    [Description("Move an item to another container.")]
    public Task<CallToolResult> MoveItemAsync(
        [Description("The item to move (GUID).")] Guid itemId,
        [Description("The destination container (GUID).")] Guid newContainerId,
        CancellationToken cancellationToken) =>
        _executor.WriteAsync(async token =>
        {
            RequireId(itemId, "itemId");
            RequireId(newContainerId, "newContainerId");
            await _inventory.MoveItemAsync(itemId, newContainerId, token);
            return await LocationAsync(itemId, token);
        }, cancellationToken);

    [McpServerTool(Name = "duplicate_container", Destructive = false, Idempotent = false)]
    [Description("Deep-copy a container, every descendant container and item, and all field values with new " +
                 "ids. The copy stays in the same parent. Root, the main container, and Unallocated cannot " +
                 "be duplicated. Returns the new container's id and path.")]
    public Task<CallToolResult> DuplicateContainerAsync(
        [Description("The container to copy (GUID).")] Guid containerId,
        [Description("Optional name for the copy. When omitted, a \" (copy)\" suffix is used.")]
        string? newName = null,
        CancellationToken cancellationToken = default) =>
        _executor.WriteAsync(async token =>
        {
            RequireId(containerId, "containerId");
            Guid id = await _inventory.DuplicateContainerAsync(containerId, newName, token);
            return await LocationAsync(id, token);
        }, cancellationToken);

    [McpServerTool(Name = "duplicate_item", Destructive = false, Idempotent = false)]
    [Description("Copy one item and its field values with new ids into the same container. Returns the new " +
                 "item's id and path.")]
    public Task<CallToolResult> DuplicateItemAsync(
        [Description("The item to copy (GUID).")] Guid itemId,
        [Description("Optional name for the copy. When omitted, a \" (copy)\" suffix is used.")]
        string? newName = null,
        CancellationToken cancellationToken = default) =>
        _executor.WriteAsync(async token =>
        {
            RequireId(itemId, "itemId");
            Guid id = await _inventory.DuplicateItemAsync(itemId, newName, token);
            return await LocationAsync(id, token);
        }, cancellationToken);

    [McpServerTool(Name = "delete_container", Destructive = true, Idempotent = true)]
    [Description("Delete a container. mode must be exactly 'reparentChildren' (the default) or " +
                 "'deleteContents'; numbers and combinations are rejected. reparentChildren moves direct " +
                 "children to Unallocated; deleteContents deletes the whole subtree. Root, the main " +
                 "container, and Unallocated cannot be deleted. Review get_subtree_summary first, pass " +
                 "confirm=true, and pass the container's exact current name to guard the delete.")]
    public Task<CallToolResult> DeleteContainerAsync(
        [Description("The container to delete (GUID).")] Guid containerId,
        [Description("Must be true. Set it only after reviewing the effect.")] bool confirm,
        [Description("The container's exact current name. A missing or different name deletes nothing.")]
        string? expectedName = null,
        [Description("'reparentChildren' (default) or 'deleteContents'. The second destroys the whole subtree.")]
        string? mode = null,
        CancellationToken cancellationToken = default) =>
        _executor.DeleteAsync(async token =>
        {
            RequireId(containerId, "containerId");
            RequireConfirmation(confirm, "deleting a container");

            NodeDetails node = await RequireNodeAsync(containerId, token);
            if (node.Kind != NodeKind.Container)
            {
                throw UnsupportedNodeKind(node, "container");
            }

            RequireExpectedName(node.Name, expectedName);

            DeleteContainerResult result = await _inventory.DeleteContainerAsync(
                containerId,
                ParseDeleteMode(mode),
                token);

            return new DeletedContainer(containerId, node.Name, result);
        }, cancellationToken);

    [McpServerTool(Name = "delete_item", Destructive = true, Idempotent = true)]
    [Description("Delete an item and its field values. Requires confirm=true and the item's exact current " +
                 "name.")]
    public Task<CallToolResult> DeleteItemAsync(
        [Description("The item to delete (GUID).")] Guid itemId,
        [Description("Must be true. Set it only after reviewing the effect.")] bool confirm,
        [Description("The item's exact current name. A missing or different name deletes nothing.")]
        string? expectedName = null,
        CancellationToken cancellationToken = default) =>
        _executor.DeleteAsync(async token =>
        {
            RequireId(itemId, "itemId");
            RequireConfirmation(confirm, "deleting an item");

            NodeDetails node = await RequireNodeAsync(itemId, token);
            if (node.Kind != NodeKind.Item)
            {
                throw UnsupportedNodeKind(node, "item");
            }

            RequireExpectedName(node.Name, expectedName);

            await _inventory.DeleteItemAsync(itemId, token);

            return new DeletedItem(itemId, node.Name, node.ParentContainerId ?? Guid.Empty);
        }, cancellationToken);

    private static ContainerDeleteMode ParseDeleteMode(string? mode)
    {
        string value = mode?.Trim() ?? string.Empty;

        if (value.Length == 0 || value.Equals("reparentChildren", StringComparison.OrdinalIgnoreCase))
        {
            return ContainerDeleteMode.ReparentChildren;
        }

        if (value.Equals("deleteContents", StringComparison.OrdinalIgnoreCase))
        {
            return ContainerDeleteMode.DeleteContents;
        }

        // Enum.TryParse would accept "0", "1", and comma-separated combinations,
        // which is exactly how a caller deletes more than it reviewed.
        throw new ToolFailureException(
            ToolErrorCodes.InvalidRequest,
            "mode must be exactly 'reparentChildren' or 'deleteContents'.");
    }

    private static void RequireConfirmation(bool confirm, string action)
    {
        if (!confirm)
        {
            throw new ToolFailureException(
                ToolErrorCodes.ConfirmationRequired,
                $"Set confirm=true to approve {action}.");
        }
    }

    private static void RequireId(Guid id, string parameterName)
    {
        if (id == Guid.Empty)
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                $"{parameterName} must be a non-empty GUID.");
        }
    }

    /// <summary>
    /// A date can be replaced or cleared, never both: the request would otherwise
    /// leave the outcome to member ordering.
    /// </summary>
    private static void RequireDateChangesAreConsistent(UpdateItemToolRequest request)
    {
        if (request.ClearExpiryDate && request.ExpiryDate is not null)
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                "Pass either expiryDate or clearExpiryDate=true, not both.");
        }

        if (request.ClearMaintenanceDate && request.MaintenanceDate is not null)
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                "Pass either maintenanceDate or clearMaintenanceDate=true, not both.");
        }
    }

    private static void RequireBoundedCollections(
        IReadOnlyList<FieldValueInput>? fieldValues,
        IReadOnlyList<Guid>? removals,
        IReadOnlyList<ItemListEntryInput>? listEntries)
    {
        ToolLimits.RequireAtMost(fieldValues?.Count, ToolLimits.MaxFieldValues, "fieldValues");
        ToolLimits.RequireAtMost(removals?.Count, ToolLimits.MaxRemovals, "removeFieldDefinitionIds");
        ToolLimits.RequireAtMost(listEntries?.Count, ToolLimits.MaxListEntries, "listEntries");
    }

    private static void RequireExpectedName(string actual, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                "expectedName is required. Pass the node's exact current name; nothing was deleted.");
        }

        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new ToolFailureException(
                ToolErrorCodes.NameMismatch,
                $"The node is named '{ToolLimits.Safe(actual)}', not " +
                $"'{ToolLimits.Safe(expected)}'. Nothing was deleted.");
        }
    }

    private static ToolFailureException UnsupportedNodeKind(NodeDetails node, string expectedKind) =>
        new(
            ToolErrorCodes.InvalidRequest,
            $"'{ToolLimits.Safe(node.Name)}' is not of the expected kind ({expectedKind}). " +
            "Use the tool for its own kind of node.");

    /// <summary>
    /// Combines the node's current values with the caller's changes. Omitted
    /// values survive, and a type change starts from the caller's values alone
    /// because a field definition belongs to exactly one type.
    /// </summary>
    private static IReadOnlyList<FieldValueInput> MergeFieldValues(
        NodeDetails current,
        Guid targetTypeId,
        IReadOnlyList<FieldValueInput>? replacements,
        IReadOnlyList<Guid>? removals)
    {
        IReadOnlyList<FieldValueInput> added = replacements ?? [];
        HashSet<Guid> removedIds = [.. removals ?? []];
        HashSet<Guid> replacedIds = [.. added.Select(value => value.FieldDefinitionId)];

        if (removedIds.Overlaps(replacedIds))
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                "A field cannot be both replaced in fieldValues and listed in removeFieldDefinitionIds.");
        }

        if (targetTypeId != current.TypeId)
        {
            // The service still rejects an unconfirmed retype when the database
            // holds values of the old type.
            return added;
        }

        List<FieldValueInput> merged = [];

        foreach (FieldValueView value in current.FieldValues)
        {
            if (removedIds.Contains(value.FieldDefinitionId) ||
                replacedIds.Contains(value.FieldDefinitionId))
            {
                continue;
            }

            merged.Add(new FieldValueInput(value.FieldDefinitionId, value.NumberValue, value.TextValue));
        }

        merged.AddRange(added);
        return merged;
    }

    private async Task<NodeLocation> LocationAsync(Guid id, CancellationToken cancellationToken)
    {
        IReadOnlyList<ContainerPathNode> path = await _tree.GetPathAsync(id, cancellationToken);
        return new NodeLocation(id, path);
    }

    private async Task<NodeDetails> RequireNodeAsync(Guid id, CancellationToken cancellationToken) =>
        await _tree.GetNodeAsync(id, cancellationToken)
        ?? throw new ToolFailureException(ToolErrorCodes.NotFound, "The node was not found.");
}
