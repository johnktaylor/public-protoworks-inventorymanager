namespace InventoryManager.Core.Models;

/// <summary>
/// The result of walking the movement log's hash chain.
/// </summary>
/// <param name="IsIntact">True when every entry verified.</param>
/// <param name="EntryCount">
/// Number of entries that verified, in the whole log when it is intact.
/// </param>
/// <param name="FirstInvalidSequence">
/// The sequence of the first entry that failed, or <see langword="null"/>.
/// </param>
/// <param name="Reason">
/// Why that entry failed, or <see langword="null"/> when the chain is intact.
/// </param>
/// <remarks>
/// <paramref name="IsIntact"/> is false with a <see langword="null"/>
/// <paramref name="FirstInvalidSequence"/> when verification stopped before the
/// end because the log is larger than the verifier's bound: the chain was not
/// verified, which is not the same as finding a bad entry.
/// </remarks>
public sealed record MovementLogVerification(
    bool IsIntact,
    long EntryCount,
    long? FirstInvalidSequence,
    string? Reason);
