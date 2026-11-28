using InventoryManager.Core.Domain;

namespace InventoryManager.Mcp;

/// <summary>
/// Post-parse caps for tool arguments. The SDK has already materialised the JSON
/// body when a tool runs; these guards stop an oversized or nonsensical list from
/// reaching a service call or being copied further.
/// </summary>
internal static class ToolLimits
{
    public const int MaxFieldValues = 1_000;

    public const int MaxListEntries = ItemContentRules.MaxListEntriesPerListItem;

    public const int MaxRemovals = 1_000;

    public const int MaxTypeFields = 1_000;

    public const int MaxExpectedRemovedNames = 1_000;

    public const int MinSearchQueryLength = 2;

    public const int DefaultSearchLimit = 50;

    public const int MaxSearchLimit = 200;

    public const int DefaultChoicePageSize = 200;

    public const int MaxChoicePageSize = 1_000;

    /// <summary>
    /// Resolves a caller's page request to a bounded window. The limit is clamped
    /// to the hard cap, and an offset below zero is rejected.
    /// </summary>
    public static (int Limit, int Offset) Page(int limit, int offset, int maxLimit)
    {
        if (limit < 1)
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                "limit must be at least 1.");
        }

        if (offset < 0)
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                "offset must be zero or greater.");
        }

        return (Math.Min(limit, maxLimit), offset);
    }

    /// <summary>Fails with a structured tool error when a list is over its cap.</summary>
    public static void RequireAtMost(int? count, int max, string parameterName)
    {
        if (count > max)
        {
            throw new ToolFailureException(
                ToolErrorCodes.InvalidRequest,
                $"{parameterName} may contain at most {max} entries.");
        }
    }

    /// <summary>
    /// Caller text safe to echo in an error. Tool errors reach a terminal and a
    /// model, so control and format characters are replaced and long values are
    /// truncated.
    /// </summary>
    public static string Safe(string? value) => ItemContentRules.FormatForMessage(value);
}
