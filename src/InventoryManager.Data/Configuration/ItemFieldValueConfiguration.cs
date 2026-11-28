using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ItemFieldValueConfiguration : IEntityTypeConfiguration<ItemFieldValue>
{
    public void Configure(EntityTypeBuilder<ItemFieldValue> builder)
    {
        builder.ToTable("ItemFieldValues", table =>
            table.HasCheckConstraint(
                "CK_ItemFieldValues_OneValue",
                "(\"NumberValue\" IS NULL) <> (\"TextValue\" IS NULL)"));

        builder.HasKey(value => value.Id);

        builder.HasIndex(value => new { value.ItemId, value.FieldDefinitionId }).IsUnique();
        builder.HasIndex(value => value.FieldDefinitionId);

        builder.HasOne(value => value.Item)
            .WithMany(item => item.FieldValues)
            .HasForeignKey(value => value.ItemId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(value => value.FieldDefinition)
            .WithMany(definition => definition.Values)
            .HasForeignKey(value => value.FieldDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
