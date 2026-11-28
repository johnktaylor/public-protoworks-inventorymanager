using System.Text.Json;
using InventoryManager.Core.Errors;
using Microsoft.Extensions.Logging;
using ModelContextProtocol.Protocol;

namespace InventoryManager.Mcp;

/// <summary>
/// Runs tool bodies with a timeout and turns every failure into a readable tool
/// error. Domain messages are preserved; unexpected exceptions are not leaked to
/// the client, only their type and message are logged.
/// </summary>
public sealed class ToolExecutor
{
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan TransferTimeout = TimeSpan.FromMinutes(5);

    private readonly bool _readOnly;
    private readonly ILogger<ToolExecutor> _logger;

    public ToolExecutor(McpHostOptions options, ILogger<ToolExecutor> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);

        _readOnly = options.ReadOnly;
        _logger = logger;
    }

    /// <summary>True when the host was started with <c>--read-only</c>.</summary>
    public bool IsReadOnly => _readOnly;

    public Task<CallToolResult> ReadAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken) =>
        ExecuteAsync(action, ReadTimeout, requiresWrite: false, cancellationToken);

    public Task<CallToolResult> WriteAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken) =>
        ExecuteAsync(action, WriteTimeout, requiresWrite: true, cancellationToken);

    public Task<CallToolResult> DeleteAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken) =>
        ExecuteAsync(action, WriteTimeout, requiresWrite: true, cancellationToken);

    public Task<CallToolResult> ExportAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken) =>
        ExecuteAsync(action, TransferTimeout, requiresWrite: false, cancellationToken);

    public Task<CallToolResult> ImportAsync<T>(
        Func<CancellationToken, Task<T>> action,
        CancellationToken cancellationToken) =>
        ExecuteAsync(action, TransferTimeout, requiresWrite: true, cancellationToken);

    private Task<CallToolResult> ExecuteAsync<T>(
        Func<CancellationToken, Task<T>> action,
        TimeSpan timeout,
        bool requiresWrite,
        CancellationToken cancellationToken)
    {
        if (requiresWrite && _readOnly)
        {
            return Task.FromResult(Failure(
                ToolErrorCodes.ReadOnly,
                "This server was started with --read-only, so it cannot change the inventory."));
        }

        return ExecuteCoreAsync(action, timeout, cancellationToken);
    }

    private async Task<CallToolResult> ExecuteCoreAsync<T>(
        Func<CancellationToken, Task<T>> action,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        try
        {
            T result = await action(timeoutSource.Token);
            return Success(result);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return Failure(
                ToolErrorCodes.Timeout,
                "The operation took too long and was stopped. The database is unchanged unless " +
                "the tool finished before the timeout.");
        }
        catch (Exception exception)
        {
            ToolError error = ToolErrorMapper.Map(exception);

            if (error.Code == ToolErrorCodes.InternalError)
            {
                // The client only sees a generic message. Log only the exception
                // type: a DbUpdate or SQLite message can contain SQL and paths,
                // and field values must never reach the log.
                _logger.LogError(
                    "An MCP tool failed unexpectedly with {ExceptionType}",
                    exception.GetType().FullName);
            }

            return new CallToolResult
            {
                IsError = true,
                Content = [Text(error)],
            };
        }
    }

    private static CallToolResult Success<T>(T result) =>
        new()
        {
            Content = [Text(result)],
        };

    private static CallToolResult Failure(string code, string message) =>
        new()
        {
            IsError = true,
            Content = [Text(new ToolError(code, message))],
        };

    private static TextContentBlock Text<T>(T value) =>
        new()
        {
            Text = JsonSerializer.Serialize(value, ToolJson.Options),
        };
}
