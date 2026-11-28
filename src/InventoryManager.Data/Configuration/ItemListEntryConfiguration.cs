using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// Ordered checklist content of a List item. Entries are content, not tree
/// nodes; they cascade with the owning item. The type-kind ownership rule is
/// enforced by the service because it spans tables.
/// </summary>
internal sealed class ItemListEntryConfiguration : IEntityTypeConfiguration<ItemListEntry>
{
    public void Configure(EntityTypeBuilder<ItemListEntry> builder)
    {
        builder.ToTable("ItemListEntries", table =>
        {
            table.HasCheckConstraint(
                "CK_ItemListEntries_DisplayOrder",
                "\"DisplayOrder\" >= 0");
            table.HasCheckConstraint(
                "CK_ItemListEntries_IsChecked",
                "\"IsChecked\" IN (0, 1)");
        });

        builder.HasKey(entry => entry.Id);

        builder.Property(entry => entry.Text)
            .IsRequired()
            .HasMaxLength(ItemContentRules.MaxListItemTextLength);

        builder.Property(entry => entry.CreatedAt).IsRequired();
        builder.Property(entry => entry.UpdatedAt).IsRequired();

        builder.HasIndex(entry => entry.ItemId);
        builder.HasIndex(entry => new { entry.ItemId, entry.DisplayOrder });

        builder.HasOne(entry => entry.Item)
            .WithMany(item => item.ListEntries)
            .HasForeignKey(entry => entry.ItemId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
    }
}
