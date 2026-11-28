using System.Diagnostics;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;
using Microsoft.AspNetCore.Http;

namespace InventoryManager.Server.Http;

/// <summary>
/// Translates domain and request failures into the documented status codes. An
/// unexpected exception becomes a generic 500: stack traces, SQL, paths, and
/// password details never reach the client.
/// </summary>
internal sealed class ApiExceptionMiddleware
{
    private readonly RequestDelegate _next;

    public ApiExceptionMiddleware(RequestDelegate next)
    {
        _next = next;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client went away; there is nobody to answer.
        }
        catch (AuthenticationFailedException exception)
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status401Unauthorized,
                "Authentication failed",
                exception.Message);
        }
        catch (InventoryRuleException exception) when (exception.IsConflict)
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status409Conflict,
                "Conflict",
                exception.Message);
        }
        catch (InventoryRuleException exception)
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status400BadRequest,
                "The request is not valid",
                exception.Message);
        }
        catch (BadRequestException exception)
        {
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status400BadRequest,
                "The request is not valid",
                exception.Message);
        }
        catch (BadHttpRequestException exception)
        {
            bool tooLarge = exception.StatusCode == StatusCodes.Status413PayloadTooLarge;

            await ApiProblem.WriteAsync(
                context,
                tooLarge ? StatusCodes.Status413PayloadTooLarge : StatusCodes.Status400BadRequest,
                tooLarge ? "Request too large" : "The request is not valid",
                tooLarge
                    ? "The request body must be 64 KiB or smaller."
                    : "The request body is missing or malformed.");
        }
        catch (Exception exception) when (!context.Response.HasStarted)
        {
            // Local trace only: the client gets no internals.
            Trace.TraceError($"Inventory web API failure: {exception}");
            await ApiProblem.WriteAsync(
                context,
                StatusCodes.Status500InternalServerError,
                "Server error",
                "An unexpected error occurred. The request was not completed.");
        }
    }
}
