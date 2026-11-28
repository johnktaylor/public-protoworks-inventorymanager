using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace InventoryManager.Server.Http;

/// <summary>Writes an RFC 7807 problem response with no internal detail.</summary>
internal static class ApiProblem
{
    public static async Task WriteAsync(
        HttpContext context,
        int statusCode,
        string title,
        string detail)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = statusCode;
        context.Response.Headers.CacheControl = "no-store";

        ProblemDetails problem = new()
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
        };

        // The overload sets the response content type; WriteAsJsonAsync would
        // otherwise overwrite it with application/json.
        await context.Response.WriteAsJsonAsync(
            problem,
            options: null,
            contentType: "application/problem+json; charset=utf-8",
            cancellationToken: context.RequestAborted);
    }
}
