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

/// <summary>The item and container type catalog, profiles, and database default profile.</summary>
internal static class TypeEndpoints
{
    public static void MapTypeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/types", GetTypesAsync);
        endpoints.MapPut("/api/database/profile", UpdateDefaultProfileAsync);
        endpoints.MapPut("/api/database/virtual-grouping", UpdateVirtualGroupingAsync);
        endpoints.MapPut("/api/database/item-sort", UpdateItemSortAsync);
    }

    private static async Task<IResult> GetTypesAsync(
        IInventoryTypeService types,
        IDatabaseProfileService profileService,
        IVirtualGroupingService virtualGrouping,
        IItemSortService itemSort,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ItemTypeDetails> itemTypes = await types.GetItemTypesAsync(cancellationToken);
        IReadOnlyList<ContainerTypeDetails> containerTypes =
            await types.GetContainerTypesAsync(cancellationToken);
        IReadOnlyList<InventoryProfileSummary> profiles = profileService.GetProfiles();
        string defaultProfileKey = await profileService.GetDefaultProfileKeyAsync(cancellationToken);
        bool virtualGroupingEnabled = await virtualGrouping.GetGlobalEnabledAsync(cancellationToken);
        GlobalItemSortSettings sortSettings = await itemSort.GetGlobalSortAsync(cancellationToken);

        TypesDto response = new(
            itemTypes.Select(ApiMapping.ToDto).ToList(),
            containerTypes.Select(ApiMapping.ToDto).ToList(),
            profiles.Select(ApiMapping.ToDto).ToList(),
            defaultProfileKey,
            virtualGroupingEnabled,
            sortSettings.Field,
            sortSettings.Direction);

        return Results.Ok(response);
    }

    private static async Task<IResult> UpdateDefaultProfileAsync(
        HttpContext httpContext,
        IDatabaseProfileService profileService,
        CancellationToken cancellationToken)
    {
        UpdateDefaultProfileRequest request =
            await JsonRequest.ReadAsync<UpdateDefaultProfileRequest>(httpContext, cancellationToken);

        await profileService.SetDefaultProfileAsync(request.ProfileKey ?? string.Empty, cancellationToken);
        string updatedKey = await profileService.GetDefaultProfileKeyAsync(cancellationToken);

        return Results.Ok(new DatabaseProfileDto(updatedKey));
    }

    private static async Task<IResult> UpdateVirtualGroupingAsync(
        HttpContext httpContext,
        IVirtualGroupingService virtualGrouping,
        CancellationToken cancellationToken)
    {
        UpdateVirtualGroupingRequest request =
            await JsonRequest.ReadAsync<UpdateVirtualGroupingRequest>(httpContext, cancellationToken);

        if (request.Enabled is not bool enabled)
        {
            return ApiResults.BadRequest("enabled is required.");
        }

        await virtualGrouping.SetGlobalEnabledAsync(enabled, cancellationToken);
        bool updated = await virtualGrouping.GetGlobalEnabledAsync(cancellationToken);

        return Results.Ok(new DatabaseVirtualGroupingDto(updated));
    }

    private static async Task<IResult> UpdateItemSortAsync(
        HttpContext httpContext,
        IItemSortService itemSort,
        CancellationToken cancellationToken)
    {
        UpdateDatabaseItemSortRequest request =
            await JsonRequest.ReadAsync<UpdateDatabaseItemSortRequest>(httpContext, cancellationToken);

        if (request.Field is not ItemSortField field || !Enum.IsDefined(field))
        {
            return ApiResults.BadRequest("field must be Name, ExpiryDate, or MaintenanceDate.");
        }

        if (request.Direction is not SortDirection direction || !Enum.IsDefined(direction))
        {
            return ApiResults.BadRequest("direction must be Ascending or Descending.");
        }

        await itemSort.SetGlobalSortAsync(field, direction, cancellationToken);
        GlobalItemSortSettings updated = await itemSort.GetGlobalSortAsync(cancellationToken);

        return Results.Ok(new DatabaseItemSortDto(updated.Field, updated.Direction));
    }
}
