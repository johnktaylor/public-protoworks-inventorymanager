using InventoryManager.Server.Http;
using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Hosting;

/// <summary>
/// The built SPA under <c>wwwroot</c> next to the application binary. When no
/// build is present the fallback returns a small page that explains how to make
/// one instead of a blank screen or a directory listing.
/// </summary>
internal sealed class SpaContent
{
    private const string PlaceholderHtml = """
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width, initial-scale=1">
          <title>Inventory Manager web app</title>
          <style>
            body { font-family: system-ui, sans-serif; margin: 3rem auto; max-width: 40rem; padding: 0 1rem; line-height: 1.5; }
            code { background: rgba(127,127,127,.15); padding: .1rem .3rem; border-radius: .2rem; }
          </style>
        </head>
        <body>
          <h1>Inventory Manager web app</h1>
          <p>The web application has not been built yet. The API is running.</p>
          <p>Build it with <code>npm ci</code> and <code>npm run build</code> in
             <code>src/InventoryManager.Server/Web</code>, then rebuild or republish the host.</p>
        </body>
        </html>
        """;

    public SpaContent(string baseDirectory)
    {
        WebRootPath = Path.Combine(baseDirectory, "wwwroot");
        IndexPath = Path.Combine(WebRootPath, "index.html");
        HasIndex = File.Exists(IndexPath);
    }

    public string WebRootPath { get; }

    public string IndexPath { get; }

    public bool HasIndex { get; }

    /// <summary>
    /// Answers every non-API GET that no endpoint or static file matched. Files
    /// outside the web root are never served: only <c>index.html</c> is read here.
    /// </summary>
    public async Task HandleFallbackAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status404NotFound,
                "Not found",
                "The requested API endpoint does not exist.");
            return;
        }

        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status405MethodNotAllowed,
                "Method not allowed",
                "This path only serves the web application.");
            return;
        }

        // Only a navigation request may receive index.html. A missing hashed asset,
        // /favicon.ico, or an API-style JSON fetch must be a 404, not a 200 page.
        bool hasFileExtension = Path.HasExtension(context.Request.Path.Value);

        if (hasFileExtension || !AcceptsHtml(context.Request))
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status404NotFound,
                "Not found",
                "The requested file was not found.");
            return;
        }

        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers["Cache-Control"] = "no-store";

        if (HasIndex)
        {
            await context.Response.SendFileAsync(IndexPath, context.RequestAborted);
            return;
        }

        await context.Response.WriteAsync(PlaceholderHtml, context.RequestAborted);
    }

    private static bool AcceptsHtml(HttpRequest request)
    {
        if (request.Headers.Accept.Count == 0)
        {
            return true;
        }

        return request.Headers.Accept.Any(
            value => value is not null &&
                     value.Contains("text/html", StringComparison.OrdinalIgnoreCase));
    }
}
