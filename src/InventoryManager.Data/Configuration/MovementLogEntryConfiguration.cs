using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// The append-only movement log. <c>Sequence</c> is supplied by the service
/// rather than generated, because the hash chain needs the exact position that
/// was hashed. The triggers created by the <c>InitialCreate</c> migration reject
/// updates, deletes, and an insert that would replace an existing sequence. The
/// CHECK constraints keep every stored hash a 64-character lower-case SHA-256 and
/// every kind a known value.
/// </summary>
internal sealed class MovementLogEntryConfiguration : IEntityTypeConfiguration<MovementLogEntry>
{
    public void Configure(EntityTypeBuilder<MovementLogEntry> builder)
    {
        builder.ToTable("MovementLogEntries", table =>
        {
            table.HasCheckConstraint(
                "CK_MovementLogEntries_Sequence",
                "\"Sequence\" > 0");
            table.HasCheckConstraint(
                "CK_MovementLogEntries_NodeKind",
                "\"NodeKind\" IN ('Container', 'Item')");
            table.HasCheckConstraint(
                "CK_MovementLogEntries_HashLength",
                "length(\"Hash\") = 64");
            table.HasCheckConstraint(
                "CK_MovementLogEntries_HashShape",
                "\"Hash\" NOT GLOB '*[^0-9a-f]*'");
            table.HasCheckConstraint(
                "CK_MovementLogEntries_PreviousHashLength",
                "length(\"PreviousHash\") = 64");
            table.HasCheckConstraint(
                "CK_MovementLogEntries_PreviousHashShape",
                "\"PreviousHash\" NOT GLOB '*[^0-9a-f]*'");
        });

        builder.HasKey(entry => entry.Sequence);
        builder.Property(entry => entry.Sequence).ValueGeneratedNever();

        builder.Property(entry => entry.NodeKind)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(entry => entry.NodeName)
            .IsRequired()
            .HasMaxLength(NameRules.MaxNodeNameLength);
        builder.Property(entry => entry.FromContainerName)
            .IsRequired()
            .HasMaxLength(NameRules.MaxNodeNameLength);
        builder.Property(entry => entry.ToContainerName)
            .IsRequired()
            .HasMaxLength(NameRules.MaxNodeNameLength);

        builder.Property(entry => entry.MovedAt).IsRequired();

        builder.Property(entry => entry.PreviousHash)
            .IsRequired()
            .HasMaxLength(MovementLogChain.HashLength);
        builder.Property(entry => entry.Hash)
            .IsRequired()
            .HasMaxLength(MovementLogChain.HashLength);

        builder.HasIndex(entry => entry.NodeId);
    }
}
