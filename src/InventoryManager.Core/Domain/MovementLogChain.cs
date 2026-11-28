using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using InventoryManager.Core.Models;

namespace InventoryManager.Core.Domain;

/// <summary>
/// The tamper-evident chain over the movement log. Each entry stores the hash of
/// its own content plus the stored hash of the entry before it, so a changed,
/// reordered, or inserted row, or one removed from anywhere but the newest end,
/// makes the chain fail to verify.
/// </summary>
/// <remarks>
/// This is evidence of alteration, not of authenticity: a party with write access
/// to the database file can recompute every hash and rebuild the whole chain, and
/// deleting only the newest entries leaves a shorter chain that still verifies.
/// The chain catches accidental damage and unsophisticated edits.
/// <para>
/// This type is pure: it reads and writes no database and takes no dependency on
/// EF Core or the UI. <see cref="ComputeHash"/> and <see cref="VerifyAsync"/> are
/// the only places the canonical form exists, so the writer and the verifier
/// cannot drift apart.
/// </para>
/// </remarks>
public static class MovementLogChain
{
    /// <summary>Length of one hash as lower-case hexadecimal text.</summary>
    public const int HashLength = 64;

    /// <summary>
    /// The literal that starts the chain. Sequence 1 stores its hash as the
    /// previous hash, and it is the first line of every entry's canonical form.
    /// </summary>
    private const string GenesisLiteral = "InventoryManager/MovementLog/v1";

    /// <summary>The <see cref="MovementLogEntry.PreviousHash"/> of sequence 1.</summary>
    public static string GenesisHash { get; } = ComputeGenesisHash();

    /// <summary>
    /// Computes the hash an entry must store. The canonical form starts with the
    /// version literal on its own line, then every hashed field in a fixed order
    /// as <c>name:length:value\n</c>, where the length is the invariant-culture
    /// number of UTF-16 characters in the value. The length prefix keeps a name
    /// that contains a colon or a newline from making two different entries
    /// encode to the same text.
    /// </summary>
    /// <param name="entry">The entry; its <see cref="MovementLogEntry.Hash"/> is ignored.</param>
    public static string ComputeHash(MovementLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        StringBuilder canonical = new();
        canonical.Append(GenesisLiteral).Append('\n');
        AppendField(canonical, "sequence", entry.Sequence.ToString(CultureInfo.InvariantCulture));
        AppendField(canonical, "nodeId", entry.NodeId.ToString("D", CultureInfo.InvariantCulture));
        AppendField(canonical, "nodeKind", entry.NodeKind.ToString());
        AppendField(canonical, "nodeName", entry.NodeName);
        AppendField(
            canonical,
            "fromContainerId",
            entry.FromContainerId.ToString("D", CultureInfo.InvariantCulture));
        AppendField(canonical, "fromContainerName", entry.FromContainerName);
        AppendField(
            canonical,
            "toContainerId",
            entry.ToContainerId.ToString("D", CultureInfo.InvariantCulture));
        AppendField(canonical, "toContainerName", entry.ToContainerName);
        AppendField(
            canonical,
            "movedAtUtcTicks",
            entry.MovedAt.UtcTicks.ToString(CultureInfo.InvariantCulture));
        AppendField(canonical, "previousHash", entry.PreviousHash);

        return Hash(canonical.ToString());
    }

    /// <summary>
    /// Walks the chain in <see cref="MovementLogEntry.Sequence"/> order without
    /// loading it all. It checks that the sequences start at 1 and have no gaps,
    /// that the first entry links to <see cref="GenesisHash"/>, that every other
    /// entry links to its predecessor's stored hash, and that each stored hash
    /// matches the entry's content. The walk stops at the first invalid entry, and
    /// stops after <see cref="MovementLogLimits.MaxVerifiedEntries"/> entries with
    /// a "could not verify" result, so a crafted log cannot make it run without
    /// bound.
    /// </summary>
    /// <param name="entries">Entries already ordered by ascending sequence.</param>
    /// <param name="cancellationToken">Stops the walk early.</param>
    public static async Task<MovementLogVerification> VerifyAsync(
        IAsyncEnumerable<MovementLogEntry> entries,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(entries);

        long expectedSequence = 1;
        string previousHash = GenesisHash;
        long count = 0;

        await foreach (MovementLogEntry entry in entries
                           .WithCancellation(cancellationToken)
                           .ConfigureAwait(false))
        {
            if (count >= MovementLogLimits.MaxVerifiedEntries)
            {
                // Not an invalid entry: the log is simply larger than the
                // verifier is allowed to walk. Say so instead of claiming either
                // outcome.
                return new MovementLogVerification(
                    IsIntact: false,
                    EntryCount: count,
                    FirstInvalidSequence: null,
                    Reason:
                        $"the log has more than " +
                        $"{MovementLogLimits.MaxVerifiedEntries.ToString(CultureInfo.InvariantCulture)} " +
                        "entries, which is more than this window can verify");
            }

            if (entry.Sequence != expectedSequence)
            {
                return Broken(
                    entry.Sequence,
                    count,
                    $"entry {entry.Sequence.ToString(CultureInfo.InvariantCulture)} " +
                    $"was expected to be entry {expectedSequence.ToString(CultureInfo.InvariantCulture)}");
            }

            if (!string.Equals(entry.PreviousHash, previousHash, StringComparison.Ordinal))
            {
                return Broken(entry.Sequence, count, "its previous-hash link does not match the preceding entry");
            }

            if (!string.Equals(ComputeHash(entry), entry.Hash, StringComparison.Ordinal))
            {
                return Broken(entry.Sequence, count, "its stored hash does not match its content");
            }

            expectedSequence++;
            previousHash = entry.Hash;
            count++;
        }

        return new MovementLogVerification(
            IsIntact: true,
            EntryCount: count,
            FirstInvalidSequence: null,
            Reason: null);
    }

    private static MovementLogVerification Broken(long sequence, long verifiedCount, string reason) =>
        new(
            IsIntact: false,
            EntryCount: verifiedCount,
            FirstInvalidSequence: sequence,
            Reason: reason);

    private static void AppendField(StringBuilder builder, string name, string value) =>
        builder
            .Append(name)
            .Append(':')
            .Append(value.Length.ToString(CultureInfo.InvariantCulture))
            .Append(':')
            .Append(value)
            .Append('\n');

    private static string ComputeGenesisHash() => Hash(GenesisLiteral);

    private static string Hash(string text) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
}
