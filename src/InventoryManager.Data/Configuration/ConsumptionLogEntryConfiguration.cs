using System.Globalization;
using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// The local consumption log: one row per item quantity consumed. Nothing in a
/// row is a foreign key, because the entry must survive deleting the item or its
/// container; every name is the snapshot taken when the entry was written.
/// </summary>
internal sealed class ConsumptionLogEntryConfiguration : IEntityTypeConfiguration<ConsumptionLogEntry>
{
    /// <summary>
    /// The stored quantity must be a real number in the plausible range. A plain
    /// <c>&gt; 0</c> check also accepts positive infinity and, because SQLite orders
    /// text above every number, a text value; the storage-class test rejects text
    /// and the upper bound rejects infinity. The bound is formatted from
    /// <see cref="NumericRules.MaxQuantity"/> so the schema and the service cannot
    /// drift, but changing that constant still needs a new migration because the
    /// applied check text is part of the schema.
    /// </summary>
    private static readonly string QuantityCheckConstraint =
        "typeof(\"Quantity\") IN ('integer', 'real') " +
        "AND \"Quantity\" > 0 " +
        $"AND \"Quantity\" <= {NumericRules.MaxQuantity.ToString("0", CultureInfo.InvariantCulture)}";

    public void Configure(EntityTypeBuilder<ConsumptionLogEntry> builder)
    {
        builder.ToTable("ConsumptionLogEntries", table =>
            table.HasCheckConstraint(
                "CK_ConsumptionLogEntries_Quantity",
                QuantityCheckConstraint));

        // The id is supplied by the database, so entries are ordered by insertion
        // even when two are written in the same millisecond.
        builder.HasKey(entry => entry.Id);
        builder.Property(entry => entry.Id).ValueGeneratedOnAdd();

        builder.Property(entry => entry.ItemName)
            .IsRequired()
            .HasMaxLength(NameRules.MaxNodeNameLength);
        builder.Property(entry => entry.TypeName)
            .IsRequired()
            .HasMaxLength(NameRules.MaxTypeNameLength);
        builder.Property(entry => entry.ContainerName)
            .IsRequired()
            .HasMaxLength(NameRules.MaxNodeNameLength);

        builder.Property(entry => entry.Quantity).IsRequired();
        builder.Property(entry => entry.ConsumedAt).IsRequired();

        builder.HasIndex(entry => entry.ConsumedAt);
        builder.HasIndex(entry => entry.ItemId);
    }
}
