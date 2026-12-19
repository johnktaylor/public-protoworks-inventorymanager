using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace InventoryManager.Server.Http;

/// <summary>
/// Reads a JSON request body with the API's strict serializer. A malformed or
/// missing body becomes a 400 with a clear message instead of an unhandled
/// exception.
/// </summary>
internal static class JsonRequest
{
    public static bool HasBody(HttpRequest request) =>
        request.HttpContext.Features.Get<IHttpRequestBodyDetectionFeature>()?.CanHaveBody
        ?? (request.ContentLength is > 0 || request.Headers.ContainsKey("Transfer-Encoding"));

    public static async Task<T> ReadAsync<T>(HttpContext context, CancellationToken cancellationToken)
    {
        T? body = await DeserializeAsync<T>(context, cancellationToken);
        return body ?? throw new BadRequestException("A JSON request body is required.");
    }

    public static async Task<T?> ReadOptionalAsync<T>(HttpContext context, CancellationToken cancellationToken)
    {
        if (!HasBody(context.Request))
        {
            return default;
        }

        T? body = await DeserializeAsync<T>(context, cancellationToken);
        return body ?? throw new BadRequestException("The request body is not valid JSON for this endpoint.");
    }

    private static async Task<T?> DeserializeAsync<T>(HttpContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await context.Request.ReadFromJsonAsync<T>(cancellationToken);
        }
        catch (JsonException)
        {
            throw new BadRequestException("The request body is not valid JSON for this endpoint.");
        }
    }
}
