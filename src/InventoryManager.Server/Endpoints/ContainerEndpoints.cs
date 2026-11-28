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
        endpoints.MapGet("/api/containers/{id:guid}/path", GetPathAsync);
        endpoints.MapPost("/api/containers", CreateAsync);
        endpoints.MapPut("/api/containers/{id:guid}", UpdateAsync);
        endpoints.MapDelete("/api/containers/{id:guid}", DeleteAsync);
        endpoints.MapPost("/api/containers/{id:guid}/move", MoveAsync);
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
            ApiMapping.ToInputs(request.FieldValues));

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
            request.ExpectedUpdatedAt);

        await inventory.UpdateContainerAsync(updateRequest, cancellationToken);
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

    private static async Task<NodeDetails?> FindContainerAsync(
        Guid id,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? node = await tree.GetNodeAsync(id, cancellationToken);
        return node is { Kind: NodeKind.Container } ? node : null;
    }
}
