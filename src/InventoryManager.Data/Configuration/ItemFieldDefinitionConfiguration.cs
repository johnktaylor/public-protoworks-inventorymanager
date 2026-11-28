using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ItemFieldDefinitionConfiguration : IEntityTypeConfiguration<ItemFieldDefinition>
{
    public void Configure(EntityTypeBuilder<ItemFieldDefinition> builder)
    {
        builder.ToTable("ItemFieldDefinitions", table =>
            table.HasCheckConstraint(
                "CK_ItemFieldDefinitions_FieldType",
                "FieldType IN ('Number', 'String', 'Text')"));

        builder.HasKey(definition => definition.Id);

        builder.Property(definition => definition.Name)
            .IsRequired()
            .HasMaxLength(NameRules.MaxFieldNameLength)
            .UseCollation("NOCASE");

        builder.Property(definition => definition.FieldType)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(definition => definition.IsRequired).IsRequired();
        builder.Property(definition => definition.DisplayOrder).IsRequired();
        builder.Property(definition => definition.HelpText).HasMaxLength(NameRules.MaxHelpTextLength);

        builder.HasIndex(definition => new { definition.ItemTypeId, definition.Name }).IsUnique();

        builder.HasOne(definition => definition.ItemType)
            .WithMany(type => type.FieldDefinitions)
            .HasForeignKey(definition => definition.ItemTypeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
