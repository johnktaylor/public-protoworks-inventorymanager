namespace InventoryManager.Mcp;

/// <summary>Stable error codes returned in <see cref="ToolError.Code"/>.</summary>
public static class ToolErrorCodes
{
    public const string InvalidRequest = "invalid_request";
    public const string NotFound = "not_found";
    public const string ReadOnly = "read_only";
    public const string ConfirmationRequired = "confirmation_required";
    public const string NameMismatch = "name_mismatch";
    public const string DatabaseError = "database_error";
    public const string NotAnInventoryDatabase = "not_an_inventory_database";
    public const string ImportFailed = "import_failed";
    public const string AccessDenied = "access_denied";
    public const string Timeout = "timeout";
    public const string InternalError = "internal_error";
}
