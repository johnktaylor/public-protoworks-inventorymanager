namespace InventoryManager.Core.Domain;

/// <summary>
/// One append-only record of an item's quantity being consumed.
/// </summary>
/// <remarks>
/// The entry snapshots the item, its type, and its container as they were when
/// the quantity was consumed. None of the ids is a foreign key, so deleting the
/// item or the container leaves the history readable, and renaming either later
/// does not rewrite it.
/// </remarks>
public sealed class ConsumptionLogEntry
{
    /// <summary>Database-generated position in the log.</summary>
    public long Id { get; set; }

    public Guid ItemId { get; set; }

    public string ItemName { get; set; } = string.Empty;

    public string TypeName { get; set; } = string.Empty;

    public Guid ContainerId { get; set; }

    public string ContainerName { get; set; } = string.Empty;

    /// <summary>How much was consumed, not what remains afterwards.</summary>
    public double Quantity { get; set; }

    /// <summary>When the consumption was written, in UTC.</summary>
    public DateTimeOffset ConsumedAt { get; set; }
}
