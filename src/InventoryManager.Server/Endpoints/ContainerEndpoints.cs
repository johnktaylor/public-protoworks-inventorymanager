using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using InventoryManager.Server.Dtos;
using InventoryManager.Server.Http;
using InventoryManager.Server.Mapping;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace InventoryManager.Server.Endpoints;

/// <summary>Container reads and writes. Every write goes through <see cref="IInventoryService"/>.</summary>
internal static class ContainerEndpoints
{
    public static void MapContainerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/containers", GetContainersAsync);
        endpoints.MapGet("/api/containers/{id:guid}/children", GetChildrenAsync);
        endpoints.MapGet("/api/containers/{id:guid}/children-view", GetChildrenViewAsync);
        endpoints.MapGet("/api/containers/{id:guid}/path", GetPathAsync);
        endpoints.MapPost("/api/containers", CreateAsync);
        endpoints.MapPut("/api/containers/{id:guid}", UpdateAsync);
        endpoints.MapPut("/api/containers/{id:guid}/virtual-grouping", UpdateVirtualGroupingAsync);
        endpoints.MapPut("/api/containers/{id:guid}/item-sort", UpdateItemSortAsync);
        endpoints.MapDelete("/api/containers/{id:guid}", DeleteAsync);
        endpoints.MapPost("/api/containers/{id:guid}/move", MoveAsync);
        endpoints.MapPost("/api/containers/{id:guid}/virtual-groups/move", MoveVirtualGroupAsync);
        endpoints.MapPost("/api/containers/{id:guid}/duplicate", DuplicateAsync);
    }

    private static async Task<IResult> GetContainersAsync(
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ContainerChoice> containers = await tree.GetContainerChoicesAsync(cancellationToken);
        return Results.Ok(ApiMapping.ToContainerChoiceDtos(containers));
    }

    private static async Task<IResult> GetChildrenAsync(
        Guid id,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? container = await FindContainerAsync(id, tree, cancellationToken);

        if (container is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        IReadOnlyList<NodeSummary> children = await tree.GetChildrenAsync(id, cancellationToken);
        return Results.Ok(children.Select(ApiMapping.ToDto).ToList());
    }

    private static async Task<IResult> GetChildrenViewAsync(
        Guid id,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? container = await FindContainerAsync(id, tree, cancellationToken);

        if (container is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        ContainerChildrenView view = await tree.GetContainerChildrenViewAsync(id, cancellationToken);
        return Results.Ok(ApiMapping.ToDto(view));
    }

    private static async Task<IResult> GetPathAsync(
        Guid id,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? container = await FindContainerAsync(id, tree, cancellationToken);

        if (container is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        // The service returns Root-first ancestors without the container itself.
        // The contract's path is the display chain below Root and includes it.
        IReadOnlyList<ContainerPathNode> ancestors = await tree.GetPathAsync(id, cancellationToken);

        List<ContainerPathNodeDto> path = ancestors
            .Where(node => node.Id != ReservedContainers.RootId)
            .Select(ApiMapping.ToDto)
            .ToList();

        // Root is the one node whose display path is empty.
        if (container.Id != ReservedContainers.RootId)
        {
            path.Add(new ContainerPathNodeDto(
                container.Id,
                container.Name,
                container.TypeId,
                container.TypeName,
                container.IsSystem));
        }

        return Results.Ok(path);
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context,
        IInventoryService inventory,
        CancellationToken cancellationToken)
    {
        CreateContainerDto request =
            await JsonRequest.ReadAsync<CreateContainerDto>(context, cancellationToken);

        if (request.ContainerTypeId == Guid.Empty)
        {
            return ApiResults.BadRequest("containerTypeId is required.");
        }

        CreateContainerRequest createRequest = new(
            request.Name ?? string.Empty,
            request.ContainerTypeId,
            request.ParentContainerId,
            ApiMapping.ToInputs(request.FieldValues),
            request.VirtualGroupingMode ?? VirtualGroupingMode.Inherit,
            request.ItemSortField ?? ContainerItemSortField.Inherit,
            request.ItemSortDirection ?? ContainerSortDirection.Inherit);

        Guid id = await inventory.CreateContainerAsync(createRequest, cancellationToken);
        return Results.Created($"/api/nodes/{id:D}", new CreatedNodeDto(id));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        HttpContext context,
        IInventoryService inventory,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        if (await FindContainerAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        UpdateContainerDto request =
            await JsonRequest.ReadAsync<UpdateContainerDto>(context, cancellationToken);

        if (request.ContainerTypeId == Guid.Empty)
        {
            return ApiResults.BadRequest("containerTypeId is required.");
        }

        UpdateContainerRequest updateRequest = new(
            id,
            request.Name ?? string.Empty,
            request.ContainerTypeId,
            request.ParentContainerId,
            ApiMapping.ToInputs(request.FieldValues),
            request.ConfirmTypeChange ?? false,
            request.ExpectedUpdatedAt,
            request.VirtualGroupingMode,
            request.ItemSortField,
            request.ItemSortDirection);

        await inventory.UpdateContainerAsync(updateRequest, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateVirtualGroupingAsync(
        Guid id,
        HttpContext context,
        ITreeQueryService tree,
        IVirtualGroupingService virtualGrouping,
        CancellationToken cancellationToken)
    {
        UpdateContainerVirtualGroupingRequest request =
            await JsonRequest.ReadAsync<UpdateContainerVirtualGroupingRequest>(context, cancellationToken);

        if (request.Mode is not VirtualGroupingMode mode || !Enum.IsDefined(mode))
        {
            return ApiResults.BadRequest("mode must be Inherit, Enabled, or Disabled.");
        }

        if (await FindContainerAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        await virtualGrouping.SetContainerModeAsync(id, mode, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> UpdateItemSortAsync(
        Guid id,
        HttpContext context,
        ITreeQueryService tree,
        IItemSortService itemSort,
        CancellationToken cancellationToken)
    {
        UpdateContainerItemSortRequest request =
            await JsonRequest.ReadAsync<UpdateContainerItemSortRequest>(context, cancellationToken);

        if (request.Field is not ContainerItemSortField field || !Enum.IsDefined(field))
        {
            return ApiResults.BadRequest("field must be Inherit, Name, ExpiryDate, or MaintenanceDate.");
        }

        if (request.Direction is not ContainerSortDirection direction || !Enum.IsDefined(direction))
        {
            return ApiResults.BadRequest("direction must be Inherit, Ascending, or Descending.");
        }

        if (await FindContainerAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        await itemSort.SetContainerSortAsync(id, field, direction, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(
        Guid id,
        string? mode,
        IInventoryService inventory,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        ContainerDeleteMode deleteMode = mode switch
        {
            "cascade" => ContainerDeleteMode.DeleteContents,
            "reparent" => ContainerDeleteMode.ReparentChildren,
            _ => throw new BadRequestException("mode must be 'cascade' or 'reparent'."),
        };

        if (await FindContainerAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        DeleteContainerResult result = await inventory.DeleteContainerAsync(
            id,
            deleteMode,
            cancellationToken);

        return Results.Ok(new DeleteContainerDto(
            result.DeletedContainers,
            result.DeletedItems,
            result.ReparentedContainers,
            result.ReparentedItems));
    }

    private static async Task<IResult> MoveAsync(
        Guid id,
        HttpContext context,
        IInventoryService inventory,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        MoveNodeDto request = await JsonRequest.ReadAsync<MoveNodeDto>(context, cancellationToken);

        if (request.ContainerId == Guid.Empty)
        {
            return ApiResults.BadRequest("containerId is required.");
        }

        if (await FindContainerAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        await inventory.MoveContainerAsync(id, request.ContainerId, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> MoveVirtualGroupAsync(
        Guid id,
        HttpContext context,
        IInventoryService inventory,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        MoveVirtualGroupDto request =
            await JsonRequest.ReadAsync<MoveVirtualGroupDto>(context, cancellationToken);

        if (request.ContainerId == Guid.Empty)
        {
            return ApiResults.BadRequest("containerId is required.");
        }

        if (string.IsNullOrWhiteSpace(request.GroupKey) || !VirtualItemGrouper.IsValidGroupKey(request.GroupKey))
        {
            return ApiResults.BadRequest("groupKey must be a 64-character lowercase hexadecimal string.");
        }

        if (id == ReservedContainers.RootId)
        {
            return ApiResults.BadRequest("Root cannot hold items.");
        }

        if (await FindContainerAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        ContainerChildrenView view = await tree.GetContainerChildrenViewAsync(id, cancellationToken);
        if (!view.EffectiveVirtualGroupingEnabled)
        {
            return ApiResults.BadRequest("Virtual grouping is not enabled for this container.");
        }

        if (!view.VirtualGroups.Any(group => string.Equals(group.GroupKey, request.GroupKey, StringComparison.Ordinal)))
        {
            return ApiResults.NotFound("The virtual group was not found.");
        }

        MoveVirtualGroupResult result = await inventory.MoveVirtualGroupAsync(
            id,
            request.GroupKey,
            request.ContainerId,
            cancellationToken);

        return Results.Ok(new MoveVirtualGroupResultDto(
            result.MovedItemCount,
            result.FirstMovedItemId,
            result.DestinationGroupKey));
    }

    private static async Task<IResult> DuplicateAsync(
        Guid id,
        HttpContext context,
        IInventoryService inventory,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        DuplicateNodeDto? request =
            await JsonRequest.ReadOptionalAsync<DuplicateNodeDto>(context, cancellationToken);

        if (await FindContainerAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The container was not found.");
        }

        Guid copyId = await inventory.DuplicateContainerAsync(id, request?.Name, cancellationToken);
        return Results.Created($"/api/nodes/{copyId:D}", new CreatedNodeDto(copyId));
    }

    private static async Task<NodeDetails?> FindContainerAsync(
        Guid id,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? node = await tree.GetNodeAsync(id, cancellationToken);
        return node is { Kind: NodeKind.Container } ? node : null;
    }
}
