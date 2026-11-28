namespace InventoryManager.Core.Models;

/// <summary>
/// One movement-log row as the log window shows it. Container and node names are
/// the recorded names from the time of the move, not current names.
/// </summary>
public sealed record MovementLogEntryView(
    long Sequence,
    DateTimeOffset MovedAt,
    NodeKind NodeKind,
    Guid NodeId,
    string NodeName,
    Guid FromContainerId,
    string FromContainerName,
    Guid ToContainerId,
    string ToContainerName,
    string Hash,
    string PreviousHash);
