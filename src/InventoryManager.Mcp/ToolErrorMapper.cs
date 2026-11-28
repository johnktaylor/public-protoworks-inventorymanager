using System.Text.Json;
using InventoryManager.Core.Domain;
using InventoryManager.Core.Errors;

namespace InventoryManager.Mcp;

/// <summary>Maps exceptions to the stable codes in <see cref="ToolErrorCodes"/>.</summary>
internal static class ToolErrorMapper
{
    public static ToolError Map(Exception exception) => exception switch
    {
        ToolFailureException failure => new ToolError(failure.Code, failure.Message),
        InventoryRuleException => new ToolError(ToolErrorCodes.InvalidRequest, exception.Message),
        ImportException => new ToolError(ToolErrorCodes.ImportFailed, exception.Message),
        NotAInventoryDatabaseException => new ToolError(ToolErrorCodes.NotAnInventoryDatabase, exception.Message),
        InventoryFileException => new ToolError(ToolErrorCodes.DatabaseError, exception.Message),
        FileNotFoundException => new ToolError(
            ToolErrorCodes.NotFound,
            "The file was not found."),
        DirectoryNotFoundException => new ToolError(
            ToolErrorCodes.NotFound,
            "The selected directory was not found."),
        UnauthorizedAccessException => new ToolError(
            ToolErrorCodes.AccessDenied,
            "Access to the selected file was denied."),
        JsonException => new ToolError(
            ToolErrorCodes.InvalidRequest,
            "The request arguments were not valid JSON for this tool."),
        ArgumentException => new ToolError(ToolErrorCodes.InvalidRequest, exception.Message),
        IOException => new ToolError(
            ToolErrorCodes.DatabaseError,
            "The selected file could not be read or written. Check that it is not in use and try again."),
        _ => new ToolError(ToolErrorCodes.InternalError, "An unexpected error occurred."),
    };
}
