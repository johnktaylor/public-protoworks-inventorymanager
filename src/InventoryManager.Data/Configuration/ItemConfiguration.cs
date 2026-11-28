using System.Globalization;
using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ItemConfiguration : IEntityTypeConfiguration<Item>
{
    /// <summary>
    /// The minimum quantity must be a real number in the plausible range. A plain
    /// <c>&gt;= 0</c> check would still accept text (which SQLite orders above every
    /// number) and positive infinity, so the storage class is checked too. The
    /// upper bound is formatted from <see cref="NumericRules.MaxQuantity"/> so the
    /// schema and the service cannot drift apart.
    /// </summary>
    private static readonly string MinimumQuantityCheckConstraint =
        "typeof(MinimumQuantity) IN ('integer', 'real') AND " +
        "MinimumQuantity >= 0 AND " +
        $"MinimumQuantity <= {NumericRules.MaxQuantity.ToString("0", CultureInfo.InvariantCulture)}";

    public void Configure(EntityTypeBuilder<Item> builder)
    {
        builder.ToTable("Items", table =>
        {
            table.HasCheckConstraint("CK_Items_NotInRoot", ReservedStructureSql.ItemsNotInRoot);
            table.HasCheckConstraint("CK_Items_MinimumQuantity", MinimumQuantityCheckConstraint);
        });

        builder.HasKey(item => item.Id);

        builder.Property(item => item.Name)
            .IsRequired()
            .HasMaxLength(NameRules.MaxNodeNameLength);

        builder.Property(item => item.MinimumQuantity)
            .IsRequired()
            .HasDefaultValue(0d);

        builder.Property(item => item.CreatedAt).IsRequired();
        builder.Property(item => item.UpdatedAt).IsRequired();

        builder.HasIndex(item => item.ContainerId);
        builder.HasIndex(item => item.ItemTypeId);

        // Items are leaves: a container reference is required and deleting a
        // container must go through the service so it can cascade or reparent.
        builder.HasOne(item => item.Container)
            .WithMany()
            .HasForeignKey(item => item.ContainerId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(item => item.ItemType)
            .WithMany()
            .HasForeignKey(item => item.ItemTypeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
