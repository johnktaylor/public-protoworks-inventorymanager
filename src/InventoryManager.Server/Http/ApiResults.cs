using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Http;

/// <summary>Small helpers that keep endpoint bodies focused on the domain call.</summary>
internal static class ApiResults
{
    public static IResult NotFound(string detail) =>
        Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Not found",
            detail: detail);

    public static IResult BadRequest(string detail) =>
        Results.Problem(
            statusCode: StatusCodes.Status400BadRequest,
            title: "The request is not valid",
            detail: detail);
}
