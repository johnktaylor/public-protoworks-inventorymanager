using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Http;

/// <summary>
/// The API accepts JSON only. A request that carries a body must declare
/// <c>application/json</c>; bodyless requests such as DELETE are left alone.
/// </summary>
internal sealed class JsonContentTypeMiddleware
{
    private readonly RequestDelegate _next;

    public JsonContentTypeMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api") && JsonRequest.HasBody(context.Request) &&
            !context.Request.HasJsonContentType())
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status415UnsupportedMediaType,
                "Unsupported media type",
                "Send the request body as application/json.");
            return;
        }

        await _next(context);
    }
}
