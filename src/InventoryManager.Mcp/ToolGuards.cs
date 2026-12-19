namespace InventoryManager.Mcp;

/// <summary>
/// Shared guard helpers for MCP tool classes.
/// </summary>
internal static class ToolGuards
{
    public static void RequireConfirmation(bool confirm, string action)
    {
        if (!confirm)
        {
            throw new ToolFailureException(
                ToolErrorCodes.ConfirmationRequired,
                $"Set confirm=true to approve {action}.");
        }
    }
}
