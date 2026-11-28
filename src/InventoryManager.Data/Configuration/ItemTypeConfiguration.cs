using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ItemTypeConfiguration : IEntityTypeConfiguration<ItemType>
{
    public void Configure(EntityTypeBuilder<ItemType> builder)
    {
        builder.ToTable("ItemTypes", table =>
            table.HasCheckConstraint(
                "CK_ItemTypes_Kind",
                "Kind IN ('Food', 'Equipment', 'Note', 'List', 'Attachment')"));

        builder.HasKey(type => type.Id);

        builder.Property(type => type.Name)
            .IsRequired()
            .HasMaxLength(NameRules.MaxTypeNameLength)
            .UseCollation("NOCASE");

        builder.Property(type => type.IconKey)
            .HasMaxLength(TypeIconKeys.MaxLength);

        builder.Property(type => type.Kind)
            .IsRequired()
            .HasConversion<string>()
            .HasMaxLength(20);

        builder.Property(type => type.IsBuiltIn).IsRequired();
        builder.Property(type => type.DisplayOrder).IsRequired();

        builder.HasIndex(type => type.Name).IsUnique();
    }
}
