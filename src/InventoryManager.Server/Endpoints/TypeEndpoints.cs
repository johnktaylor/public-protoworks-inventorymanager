using InventoryManager.Core.Abstractions;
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
    }

    private static async Task<IResult> GetTypesAsync(
        IInventoryTypeService types,
        IDatabaseProfileService profileService,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ItemTypeDetails> itemTypes = await types.GetItemTypesAsync(cancellationToken);
        IReadOnlyList<ContainerTypeDetails> containerTypes =
            await types.GetContainerTypesAsync(cancellationToken);
        IReadOnlyList<InventoryProfileSummary> profiles = profileService.GetProfiles();
        string defaultProfileKey = await profileService.GetDefaultProfileKeyAsync(cancellationToken);

        TypesDto response = new(
            itemTypes.Select(ApiMapping.ToDto).ToList(),
            containerTypes.Select(ApiMapping.ToDto).ToList(),
            profiles.Select(ApiMapping.ToDto).ToList(),
            defaultProfileKey);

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
}
