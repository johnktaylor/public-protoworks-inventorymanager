using System.ComponentModel;
using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace InventoryManager.Mcp;

/// <summary>Item and container type tools, profiles, and field definitions.</summary>
[McpServerToolType]
public sealed class InventoryTypeTools
{
    private readonly IInventoryTypeService _types;
    private readonly ToolExecutor _executor;
    private readonly IDatabaseProfileService? _profiles;

    public InventoryTypeTools(
        IInventoryTypeService types,
        ToolExecutor executor,
        IDatabaseProfileService? profiles = null)
    {
        _types = types;
        _executor = executor;
        _profiles = profiles;
    }

    [McpServerTool(Name = "list_profiles", ReadOnly = true, Idempotent = true)]
    [Description("List available inventory management profiles and report the active database's default profile key.")]
    public Task<CallToolResult> ListProfilesAsync(CancellationToken cancellationToken = default) =>
        _executor.ReadAsync(async token =>
        {
            if (_profiles is null)
            {
                return new ProfileCatalogInfo(
                    BuiltInTypes.DefaultProfileKey,
                    InventoryProfileCatalog.BuiltIn.Profiles);
            }

            string defaultKey = await _profiles.GetDefaultProfileKeyAsync(token);
            return new ProfileCatalogInfo(defaultKey, _profiles.GetProfiles());
        }, cancellationToken);

    [McpServerTool(Name = "set_default_profile", Destructive = false, Idempotent = true)]
    [Description("Set the active database's default inventory profile key. Types from all profiles remain " +
                 "available in the database; this updates which profile is selected by default.")]
    public Task<CallToolResult> SetDefaultProfileAsync(
        [Description("The profile key (slug) returned by list_profiles, e.g. 'electronics-workshop'.")]
        string profileKey,
        CancellationToken cancellationToken = default) =>
        _executor.WriteAsync(async token =>
        {
            if (_profiles is null)
            {
                throw new ToolFailureException(
                    ToolErrorCodes.InternalError,
                    "The profile service is not available.");
            }

            await _profiles.SetDefaultProfileAsync(profileKey, token);
            string updatedKey = await _profiles.GetDefaultProfileKeyAsync(token);
            return new DatabaseProfileInfo(updatedKey);
        }, cancellationToken);

    [McpServerTool(Name = "list_item_types", ReadOnly = true, Idempotent = true)]
    [Description("List item types with their Food/Equipment kind, icon, profile keys, and field definitions. " +
                 "Optionally filter by profileKey (custom types and reserved Note/List/Attachment types remain included). " +
                 "Use the returned definition ids in fieldValues.")]
    public Task<CallToolResult> ListItemTypesAsync(
        [Description("Optional profile key to filter by (from list_profiles). Omit to return all item types.")]
        string? profileKey = null,
        CancellationToken cancellationToken = default) =>
        _executor.ReadAsync<IReadOnlyList<ItemTypeDetails>>(async token =>
        {
            IReadOnlyList<ItemTypeDetails> types = await _types.GetItemTypesAsync(token);
            string? normalizedKey = NormalizeOptionalProfileFilter(profileKey);

            if (normalizedKey is null)
            {
                return types;
            }

            return types
                .Where(type =>
                    ItemKindRules.IsContent(type.Kind) ||
                    (!type.IsBuiltIn && (type.ProfileKeys is null || type.ProfileKeys.Count == 0)) ||
                    type.ProfileKeys?.Contains(normalizedKey, StringComparer.Ordinal) == true)
                .ToList();
        }, cancellationToken);

    [McpServerTool(Name = "list_container_types", ReadOnly = true, Idempotent = true)]
    [Description("List selectable container types with their profile keys and field definitions. The reserved " +
                 "system types are excluded. Optionally filter by profileKey (custom types remain included). " +
                 "Use the returned definition ids in fieldValues.")]
    public Task<CallToolResult> ListContainerTypesAsync(
        [Description("Optional profile key to filter by (from list_profiles). Omit to return all container types.")]
        string? profileKey = null,
        CancellationToken cancellationToken = default) =>
        _executor.ReadAsync<IReadOnlyList<ContainerTypeDetails>>(async token =>
        {
            IReadOnlyList<ContainerTypeDetails> types = await _types.GetContainerTypesAsync(token);
            string? normalizedKey = NormalizeOptionalProfileFilter(profileKey);

            if (normalizedKey is null)
            {
                return types;
            }

            return types
                .Where(type =>
                    (!type.IsBuiltIn && (type.ProfileKeys is null || type.ProfileKeys.Count == 0)) ||
                    type.ProfileKeys?.Contains(normalizedKey, StringComparer.Ordinal) == true)
                .ToList();
        }, cancellationToken);

    [McpServerTool(Name = "save_item_type", Destructive = true, Idempotent = false)]
    [Description("Create or update a user item type and its field definitions. A null id creates a new " +
                 "type; an existing id updates it. Built-in types can gain fields but cannot be deleted. " +
                 "A save that omits an existing field removes it and its values: pass " +
                 "confirmRemoveFields=true and list those field names in expectedRemovedFieldNames. The " +
                 "result lists the fields it removed.")]
    public Task<CallToolResult> SaveItemTypeAsync(
        [Description("The type to create or replace. FieldDefinitionRequest ids may be null for new fields.")]
        SaveItemTypeRequest request,
        [Description("The names of every field this save removes, exactly as list_item_types reports them. " +
                     "Omit or pass an empty list when the save removes no fields.")]
        IReadOnlyList<string>? expectedRemovedFieldNames = null,
        CancellationToken cancellationToken = default) =>
        _executor.WriteAsync(async token =>
        {
            ToolLimits.RequireAtMost(request.Fields?.Count, ToolLimits.MaxTypeFields, "request.fields");
            ToolLimits.RequireAtMost(
                expectedRemovedFieldNames?.Count,
                ToolLimits.MaxExpectedRemovedNames,
                "expectedRemovedFieldNames");

            IReadOnlyList<ItemTypeDetails> types = await _types.GetItemTypesAsync(token);
            ItemTypeDetails? current = types.SingleOrDefault(type => type.Id == request.Id);

            IReadOnlyList<FieldDefinitionDetails> removed = RequireRemovalApproval(
                current?.Fields,
                request.Fields,
                expectedRemovedFieldNames,
                request.ConfirmRemoveFields);

            // The echoed names are the caller's approval. The service enforces it
            // through the definition ids: it recomputes the removal set inside its
            // transaction and refuses the save unless it matches, so a field
            // another writer added or removed meanwhile is neither deleted on this
            // approval nor deleted without being reported.
            Guid id = await _types.SaveItemTypeAsync(
                request with
                {
                    ConfirmRemoveFields = removed.Count > 0,
                    ExpectedRemovedFieldIds = removed.Select(field => field.Id).ToList(),
                },
                token);

            return new SavedType(id, removed.Select(field => field.Name).ToList());
        }, cancellationToken);

    [McpServerTool(Name = "save_container_type", Destructive = true, Idempotent = false)]
    [Description("Create or update a user container type and its field definitions. A null id creates a " +
                 "new type; an existing id updates it. Built-in types can gain fields but cannot be " +
                 "deleted. A save that omits an existing field removes it and its values: pass " +
                 "confirmRemoveFields=true and list those field names in expectedRemovedFieldNames. The " +
                 "result lists the fields it removed.")]
    public Task<CallToolResult> SaveContainerTypeAsync(
        [Description("The type to create or replace. FieldDefinitionRequest ids may be null for new fields.")]
        SaveContainerTypeRequest request,
        [Description("The names of every field this save removes, exactly as list_container_types reports " +
                     "them. Omit or pass an empty list when the save removes no fields.")]
        IReadOnlyList<string>? expectedRemovedFieldNames = null,
        CancellationToken cancellationToken = default) =>
        _executor.WriteAsync(async token =>
        {
            ToolLimits.RequireAtMost(request.Fields?.Count, ToolLimits.MaxTypeFields, "request.fields");
            ToolLimits.RequireAtMost(
                expectedRemovedFieldNames?.Count,
                ToolLimits.MaxExpectedRemovedNames,
                "expectedRemovedFieldNames");

            IReadOnlyList<ContainerTypeDetails> types = await _types.GetContainerTypesAsync(token);
            ContainerTypeDetails? current = types.SingleOrDefault(type => type.Id == request.Id);

            IReadOnlyList<FieldDefinitionDetails> removed = RequireRemovalApproval(
                current?.Fields,
                request.Fields,
                expectedRemovedFieldNames,
                request.ConfirmRemoveFields);

            Guid id = await _types.SaveContainerTypeAsync(
                request with
                {
                    ConfirmRemoveFields = removed.Count > 0,
                    ExpectedRemovedFieldIds = removed.Select(field => field.Id).ToList(),
                },
                token);

            return new SavedType(id, removed.Select(field => field.Name).ToList());
        }, cancellationToken);

    [McpServerTool(Name = "delete_item_type", Destructive = true, Idempotent = true)]
    [Description("Delete a user item type and its field definitions. Fails while items use the type. " +
                 "Built-in types cannot be deleted. Requires confirm=true and the type's exact current name.")]
    public Task<CallToolResult> DeleteItemTypeAsync(
        [Description("The item type id (GUID).")] Guid itemTypeId,
        [Description("Must be true. Set it only after checking that no items use the type.")]
        bool confirm,
        [Description("The type's exact current name. A missing or different name deletes nothing.")]
        string? expectedName = null,
        CancellationToken cancellationToken = default) =>
        _executor.DeleteAsync(async token =>
        {
            RequireConfirmation(confirm, "deleting an item type");

            ItemTypeDetails type = (await _types.GetItemTypesAsync(token))
                .SingleOrDefault(candidate => candidate.Id == itemTypeId)
                ?? throw new ToolFailureException(ToolErrorCodes.NotFound, "The item type was not found.");

            RequireExpectedName(type.Name, expectedName);

            await _types.DeleteItemTypeAsync(itemTypeId, token);
            return new DeletedType(itemTypeId);
        }, cancellationToken);

    [McpServerTool(Name = "delete_container_type", Destructive = true, Idempotent = true)]
    [Description("Delete a user container type and its field definitions. Fails while containers use the " +
                 "type. Built-in and system types cannot be deleted. Requires confirm=true and the type's " +
                 "exact current name.")]
    public Task<CallToolResult> DeleteContainerTypeAsync(
        [Description("The container type id (GUID).")] Guid containerTypeId,
        [Description("Must be true. Set it only after checking that no containers use the type.")]
        bool confirm,
        [Description("The type's exact current name. A missing or different name deletes nothing.")]
        string? expectedName = null,
        CancellationToken cancellationToken = default) =>
        _executor.DeleteAsync(async token =>
        {
            RequireConfirmation(confirm, "deleting a container type");

            ContainerTypeDetails type = (await _types.GetContainerTypesAsync(token))
                .SingleOrDefault(candidate => candidate.Id == containerTypeId)
                ?? throw new ToolFailureException(ToolErrorCodes.NotFound, "The container type was not found.");

            RequireExpectedName(type.Name, expectedName);

            await _types.DeleteContainerTypeAsync(containerTypeId, token);
            return new DeletedType(containerTypeId);
        }, cancellationToken);

    private static void RequireConfirmation(bool confirm, string action)
    {
        if (!confirm)
        {
            throw new ToolFailureException(
                ToolErrorCodes.ConfirmationRequired,
                $"Set confirm=true to approve {action}.");
        }
    }

    private static void RequireExpectedName(string actual, string? expected)
    {
        if (string.IsNullOrWhiteSpace(expected))
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                "expectedName is required. Pass the type's exact current name; nothing was deleted.");
        }

        if (!string.Equals(actual, expected, StringComparison.Ordinal))
        {
            throw new ToolFailureException(
                ToolErrorCodes.NameMismatch,
                $"The type is named '{ToolLimits.Safe(actual)}', not " +
                $"'{ToolLimits.Safe(expected)}'. Nothing was deleted.");
        }
    }

    /// <summary>
    /// A save that omits a stored field definition deletes that field and every
    /// value recorded for it. The caller must name the fields it expects to lose,
    /// so a save built from a stale or partial view of the type cannot delete
    /// data silently. The returned definitions are also passed back to the
    /// service as ids, which re-checks them inside its transaction.
    /// </summary>
    /// <returns>The field definitions this save removes, empty when it removes none.</returns>
    private static IReadOnlyList<FieldDefinitionDetails> RequireRemovalApproval(
        IReadOnlyList<FieldDefinitionDetails>? currentFields,
        IReadOnlyList<FieldDefinitionRequest>? requestedFields,
        IReadOnlyList<string>? expectedRemovedFieldNames,
        bool confirmRemoveFields)
    {
        IReadOnlyList<string> expected = expectedRemovedFieldNames ?? [];

        if (currentFields is null || currentFields.Count == 0)
        {
            // A type that does not exist yet, or has no definitions, has nothing
            // to remove; an echo here describes a removal that will not happen.
            if (expected.Count > 0)
            {
                throw Mismatch("none", expected);
            }

            return [];
        }

        HashSet<Guid> requestedIds = requestedFields?
            .Select(field => field.Id)
            .OfType<Guid>()
            .ToHashSet() ?? [];

        List<FieldDefinitionDetails> removed = currentFields
            .Where(field => !requestedIds.Contains(field.Id))
            .ToList();

        if (removed.Count == 0)
        {
            if (expected.Count > 0)
            {
                throw Mismatch("none", expected);
            }

            return [];
        }

        List<string> removedNames = removed.Select(field => field.Name).ToList();
        HashSet<string> expectedSet = new(expected, StringComparer.OrdinalIgnoreCase);
        HashSet<string> removedSet = new(removedNames, StringComparer.OrdinalIgnoreCase);

        if (expected.Count != expectedSet.Count || !expectedSet.SetEquals(removedSet))
        {
            throw Mismatch(Describe(removedNames), expected);
        }

        if (!confirmRemoveFields)
        {
            throw new ToolFailureException(
                ToolErrorCodes.ConfirmationRequired,
                $"This save removes the fields {Describe(removedNames)} and deletes their values. " +
                "Set confirmRemoveFields=true to continue.");
        }

        return removed;
    }

    private static ToolFailureException Mismatch(string removed, IReadOnlyList<string> expected) =>
        new(
            ToolErrorCodes.InvalidRequest,
            $"expectedRemovedFieldNames does not match the fields this save removes ({removed}). " +
            $"The request listed: {(expected.Count == 0 ? "none" : Describe(expected))}. Nothing was changed.");

    private string? NormalizeOptionalProfileFilter(string? profileKey)
    {
        if (string.IsNullOrWhiteSpace(profileKey))
        {
            return null;
        }

        string normalized = InventoryProfileLoader.NormalizeProfileKey(profileKey);
        IReadOnlyList<InventoryProfileSummary> profiles =
            _profiles?.GetProfiles() ?? InventoryProfileCatalog.BuiltIn.Profiles;

        if (!profiles.Any(profile => string.Equals(profile.Key, normalized, StringComparison.Ordinal)))
        {
            throw new InventoryRuleException($"Unknown inventory profile '{normalized}'.");
        }

        return normalized;
    }

    private static string Describe(IReadOnlyList<string> names) =>
        string.Join(
            ", ",
            names.Select(ToolLimits.Safe).OrderBy(name => name, StringComparer.OrdinalIgnoreCase));
}
