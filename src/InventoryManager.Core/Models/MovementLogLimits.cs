namespace InventoryManager.Core.Models;

/// <summary>Bounds shared by the movement log's writer, reader, and window.</summary>
public static class MovementLogLimits
{
    /// <summary>Entries loaded by the first page and by each "Load more".</summary>
    public const int DefaultPageSize = 50;

    /// <summary>Upper bound on one page, so a caller cannot ask for everything.</summary>
    public const int MaxPageSize = 500;

    /// <summary>
    /// Longest text a reader materialises from a name column. It is above the
    /// 200-character node-name limit the writer enforces, so every name this
    /// application stores fits without being cut, and small enough that a crafted
    /// row cannot amplify memory: the three name columns cost at most about 3 KB
    /// of UTF-16 per row, and a page is at most one row over
    /// <see cref="MaxPageSize"/>.
    /// </summary>
    public const int MaxStoredNameLength = 512;

    /// <summary>
    /// Entries one verification walks before it stops and reports that the log is
    /// too large to verify. It matches the import record budget, and a real
    /// household log is orders of magnitude smaller, so the bound only fires on a
    /// crafted file and keeps the banner from stalling the window.
    /// </summary>
    public const int MaxVerifiedEntries = 200_000;

    /// <summary>
    /// Largest subtree the reader will use as a movement-log scope. The collected
    /// ids travel as one EF Core collection parameter over both the source and the
    /// destination column (the provider expands it with <c>json_each</c> rather
    /// than one placeholder per id), and the bundled SQLite provider's limit is
    /// 32,766 parameters; the tests exercise the two <c>Contains</c> predicates at
    /// this cap, so 10,000 leaves headroom for both lists at once. A household
    /// inventory with more than 10,000 containers in one subtree is not a real
    /// case. Beyond it the page reports
    /// <see cref="MovementLogPage.ScopeTooLarge"/> instead of applying a partial
    /// filter that would silently hide moves into or out of the cut containers.
    /// </summary>
    public const int MaxSubtreeContainers = 10_000;
}
