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

/// <summary>Item reads and writes. Attachment items are metadata-only here.</summary>
internal static class ItemEndpoints
{
    public static void MapItemEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost("/api/items", CreateAsync);
        endpoints.MapPut("/api/items/{id:guid}", UpdateAsync);
        endpoints.MapDelete("/api/items/{id:guid}", DeleteAsync);
        endpoints.MapPost("/api/items/{id:guid}/move", MoveAsync);
        endpoints.MapPost("/api/items/{id:guid}/duplicate", DuplicateAsync);
    }

    private static async Task<IResult> CreateAsync(
        HttpContext context,
        IInventoryService inventory,
        CancellationToken cancellationToken)
    {
        CreateItemDto request = await JsonRequest.ReadAsync<CreateItemDto>(context, cancellationToken);

        if (request.ItemTypeId == Guid.Empty)
        {
            return ApiResults.BadRequest("itemTypeId is required.");
        }

        CreateItemRequest createRequest = new(
            request.Name ?? string.Empty,
            request.ItemTypeId,
            request.ContainerId,
            request.Quantity,
            request.ExpiryDate,
            request.MaintenanceDate,
            ApiMapping.ToInputs(request.FieldValues),
            request.NoteText,
            ApiMapping.ToInputs(request.ListEntries));

        Guid id = await inventory.CreateItemAsync(createRequest, cancellationToken);
        return Results.Created($"/api/nodes/{id:D}", new CreatedNodeDto(id));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id,
        HttpContext context,
        IInventoryService inventory,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? item = await FindItemAsync(id, tree, cancellationToken);

        if (item is null)
        {
            return ApiResults.NotFound("The item was not found.");
        }

        if (item.ItemKind == ItemKind.Attachment)
        {
            return ApiResults.BadRequest(
                "Attachment items are read-only in the web API. Move or delete the item instead.");
        }

        UpdateItemDto request = await JsonRequest.ReadAsync<UpdateItemDto>(context, cancellationToken);

        if (request.ItemTypeId == Guid.Empty)
        {
            return ApiResults.BadRequest("itemTypeId is required.");
        }

        if (request.ContainerId == Guid.Empty)
        {
            return ApiResults.BadRequest("containerId is required.");
        }

        UpdateItemRequest updateRequest = new(
            id,
            request.Name ?? string.Empty,
            request.ItemTypeId,
            request.ContainerId,
            request.Quantity,
            request.ExpiryDate,
            request.MaintenanceDate,
            ApiMapping.ToInputs(request.FieldValues),
            request.ConfirmTypeChange ?? false,
            request.ExpectedUpdatedAt,
            request.NoteText,
            ApiMapping.ToInputs(request.ListEntries));

        await inventory.UpdateItemAsync(updateRequest, cancellationToken);
        return Results.NoContent();
    }

    private static async Task<IResult> DeleteAsync(
        Guid id,
        IInventoryService inventory,
        IItemAttachmentService attachments,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? item = await FindItemAsync(id, tree, cancellationToken);

        if (item is null)
        {
            return ApiResults.NotFound("The item was not found.");
        }

        if (item.ItemKind == ItemKind.Attachment)
        {
            // The attachment service owns the payload row and bumps the owning
            // container's timestamp in the same transaction.
            await attachments.DeleteAsync(id, cancellationToken: cancellationToken);
        }
        else
        {
            await inventory.DeleteItemAsync(id, cancellationToken);
        }

        return Results.NoContent();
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

        if (await FindItemAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The item was not found.");
        }

        await inventory.MoveItemAsync(id, request.ContainerId, cancellationToken);
        return Results.NoContent();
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

        if (await FindItemAsync(id, tree, cancellationToken) is null)
        {
            return ApiResults.NotFound("The item was not found.");
        }

        Guid copyId = await inventory.DuplicateItemAsync(id, request?.Name, cancellationToken);
        return Results.Created($"/api/nodes/{copyId:D}", new CreatedNodeDto(copyId));
    }

    private static async Task<NodeDetails?> FindItemAsync(
        Guid id,
        ITreeQueryService tree,
        CancellationToken cancellationToken)
    {
        NodeDetails? node = await tree.GetNodeAsync(id, cancellationToken);
        return node is { Kind: NodeKind.Item } ? node : null;
    }
}
