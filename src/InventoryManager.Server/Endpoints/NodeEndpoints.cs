using InventoryManager.Core.Abstractions;
using InventoryManager.Core.Models;
using InventoryManager.Server.Http;
using InventoryManager.Server.Mapping;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace InventoryManager.Server.Endpoints;

/// <summary>Reading one node's details. Writes live on the container and item endpoints.</summary>
internal static class NodeEndpoints
{
    public static void MapNodeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/nodes/{id:guid}", GetNodeAsync);
    }

    private static async Task<IResult> GetNodeAsync(
        Guid id,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? node = await tree.GetNodeAsync(id, cancellationToken);

        return node is null
            ? ApiResults.NotFound("The node was not found.")
            : Results.Ok(ApiMapping.ToDto(node));
    }
}
