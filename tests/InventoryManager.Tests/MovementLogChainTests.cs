using InventoryManager.Core.Domain;
using InventoryManager.Core.Models;
using Xunit;

namespace InventoryManager.Tests;

/// <summary>
/// The pure hash chain behind the movement log: canonical hashing and the
/// streaming verifier's first-invalid-entry reporting. No database is touched.
/// </summary>
public sealed class MovementLogChainTests
{
    private static readonly DateTimeOffset MovedAt = new(2026, 10, 29, 12, 0, 0, TimeSpan.Zero);

    private static readonly Guid NodeId = Guid.Parse("11111111-1111-4111-8111-111111111111");

    private static readonly Guid FromId = Guid.Parse("22222222-2222-4222-8222-222222222222");

    private static readonly Guid ToId = Guid.Parse("33333333-3333-4333-8333-333333333333");

    [Fact]
    public void GenesisHash_IsALowerCaseSha256()
    {
        Assert.Equal(MovementLogChain.HashLength, MovementLogChain.GenesisHash.Length);
        Assert.Matches("^[0-9a-f]{64}$", MovementLogChain.GenesisHash);
    }

    [Fact]
    public void ComputeHash_IsDeterministicAndIgnoresTheStoredHash()
    {
        MovementLogEntry entry = NewEntry(1, previousHash: MovementLogChain.GenesisHash);
        string first = MovementLogChain.ComputeHash(entry);

        entry.Hash = new string('a', MovementLogChain.HashLength);
        string second = MovementLogChain.ComputeHash(entry);

        Assert.Equal(first, second);
        Assert.Equal(MovementLogChain.HashLength, first.Length);
        Assert.Matches("^[0-9a-f]{64}$", first);
    }

    [Fact]
    public void ComputeHash_ChangesWhenAnyHashedFieldChanges()
    {
        string original = MovementLogChain.ComputeHash(
            NewEntry(1, previousHash: MovementLogChain.GenesisHash));

        MovementLogEntry renamed = NewEntry(1, previousHash: MovementLogChain.GenesisHash);
        renamed.NodeName = "Rice";
        MovementLogEntry moved = NewEntry(1, previousHash: MovementLogChain.GenesisHash);
        moved.ToContainerName = "Pantry";
        MovementLogEntry renumbered = NewEntry(2, previousHash: MovementLogChain.GenesisHash);

        Assert.NotEqual(original, MovementLogChain.ComputeHash(renamed));
        Assert.NotEqual(original, MovementLogChain.ComputeHash(moved));
        Assert.NotEqual(original, MovementLogChain.ComputeHash(renumbered));
    }

    [Fact]
    public void ComputeHash_LengthPrefixesNames_SoADelimiterCannotImpersonateAnotherField()
    {
        // A name that spells out another field's encoding must not hash like an
        // entry whose NodeName is just the prefix.
        MovementLogEntry withDelimiters = NewEntry(
            1,
            previousHash: MovementLogChain.GenesisHash,
            nodeName: "Beans\nnodeKind:4:Item");
        MovementLogEntry plain = NewEntry(
            1,
            previousHash: MovementLogChain.GenesisHash,
            nodeName: "Beans");

        Assert.NotEqual(
            MovementLogChain.ComputeHash(withDelimiters),
            MovementLogChain.ComputeHash(plain));
    }

    [Fact]
    public async Task VerifyAsync_WithAnIntactChain_ReportsEveryEntry()
    {
        IReadOnlyList<MovementLogEntry> chain = BuildChain(3);

        MovementLogVerification verification = await MovementLogChain.VerifyAsync(StreamAsync(chain));

        Assert.True(verification.IsIntact);
        Assert.Equal(3, verification.EntryCount);
        Assert.Null(verification.FirstInvalidSequence);
        Assert.Null(verification.Reason);
    }

    [Fact]
    public async Task VerifyAsync_WithAnEmptyChain_IsIntact()
    {
        MovementLogVerification verification =
            await MovementLogChain.VerifyAsync(StreamAsync([]));

        Assert.True(verification.IsIntact);
        Assert.Equal(0, verification.EntryCount);
    }

    [Fact]
    public async Task VerifyAsync_WithAModifiedField_StopsAtThatEntry()
    {
        List<MovementLogEntry> chain = [.. BuildChain(3)];
        chain[1].NodeName = "Tampered";

        MovementLogVerification verification = await MovementLogChain.VerifyAsync(StreamAsync(chain));

        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
        Assert.Equal(2, verification.FirstInvalidSequence);
        Assert.Equal("its stored hash does not match its content", verification.Reason);
    }

    [Fact]
    public async Task VerifyAsync_WithABrokenPreviousHashLink_StopsAtThatEntry()
    {
        List<MovementLogEntry> chain = [.. BuildChain(3)];
        chain[1].PreviousHash = new string('0', MovementLogChain.HashLength);

        MovementLogVerification verification = await MovementLogChain.VerifyAsync(StreamAsync(chain));

        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
        Assert.Equal(2, verification.FirstInvalidSequence);
        Assert.Equal("its previous-hash link does not match the preceding entry", verification.Reason);
    }

    [Fact]
    public async Task VerifyAsync_WithTheFirstEntryNotLinkedToGenesis_StopsAtEntryOne()
    {
        List<MovementLogEntry> chain = [.. BuildChain(2)];
        chain[0].PreviousHash = new string('f', MovementLogChain.HashLength);

        MovementLogVerification verification = await MovementLogChain.VerifyAsync(StreamAsync(chain));

        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.FirstInvalidSequence);
        Assert.Equal("its previous-hash link does not match the preceding entry", verification.Reason);
    }

    [Fact]
    public async Task VerifyAsync_WithANonContiguousSequence_StopsAtTheGap()
    {
        List<MovementLogEntry> chain =
        [
            BuildChain(1)[0],
            NewEntry(3, previousHash: BuildChain(1)[0].Hash),
        ];

        MovementLogVerification verification = await MovementLogChain.VerifyAsync(StreamAsync(chain));

        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
        Assert.Equal(3, verification.FirstInvalidSequence);
        Assert.Equal("entry 3 was expected to be entry 2", verification.Reason);
    }

    [Fact]
    public async Task VerifyAsync_WithADeletedMiddleEntry_StopsAtItsSuccessor()
    {
        List<MovementLogEntry> chain = [.. BuildChain(3)];
        chain.RemoveAt(1);

        MovementLogVerification verification = await MovementLogChain.VerifyAsync(StreamAsync(chain));

        Assert.False(verification.IsIntact);
        Assert.Equal(1, verification.EntryCount);
        Assert.Equal(3, verification.FirstInvalidSequence);
        Assert.Equal("entry 3 was expected to be entry 2", verification.Reason);
    }

    [Fact]
    public async Task VerifyAsync_AfterTheVerificationBound_ReportsThatTheChainCouldNotBeVerified()
    {
        MovementLogVerification verification = await MovementLogChain.VerifyAsync(
            StreamLongChainAsync(MovementLogLimits.MaxVerifiedEntries + 1));

        Assert.False(verification.IsIntact);
        Assert.Equal(MovementLogLimits.MaxVerifiedEntries, verification.EntryCount);
        Assert.Null(verification.FirstInvalidSequence);
        Assert.NotNull(verification.Reason);
        Assert.Contains(
            $"more than {MovementLogLimits.MaxVerifiedEntries} entries",
            verification.Reason);
        Assert.Contains("more than this window can verify", verification.Reason);
    }

    private static IReadOnlyList<MovementLogEntry> BuildChain(int count)
    {
        List<MovementLogEntry> entries = new(count);
        string previousHash = MovementLogChain.GenesisHash;

        for (long sequence = 1; sequence <= count; sequence++)
        {
            MovementLogEntry entry = NewEntry(sequence, previousHash);
            entry.Hash = MovementLogChain.ComputeHash(entry);
            entries.Add(entry);
            previousHash = entry.Hash;
        }

        return entries;
    }

    private static MovementLogEntry NewEntry(
        long sequence,
        string previousHash,
        string nodeName = "Beans") =>
        new()
        {
            Sequence = sequence,
            NodeId = NodeId,
            NodeKind = NodeKind.Item,
            NodeName = nodeName,
            FromContainerId = FromId,
            FromContainerName = "Home",
            ToContainerId = ToId,
            ToContainerName = "Shelf",
            MovedAt = MovedAt,
            PreviousHash = previousHash,
        };

    private static async IAsyncEnumerable<MovementLogEntry> StreamAsync(
        IEnumerable<MovementLogEntry> entries)
    {
        foreach (MovementLogEntry entry in entries)
        {
            await Task.Yield();
            yield return entry;
        }
    }

    private static async IAsyncEnumerable<MovementLogEntry> StreamLongChainAsync(int count)
    {
        string previousHash = MovementLogChain.GenesisHash;

        for (long sequence = 1; sequence <= count; sequence++)
        {
            MovementLogEntry entry = NewEntry(sequence, previousHash);
            entry.Hash = MovementLogChain.ComputeHash(entry);
            previousHash = entry.Hash;

            if (sequence % 4096 == 0)
            {
                await Task.Yield();
            }

            yield return entry;
        }
    }
}
