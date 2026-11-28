using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ContainerTypeConfiguration : IEntityTypeConfiguration<ContainerType>
{
    public void Configure(EntityTypeBuilder<ContainerType> builder)
    {
        builder.ToTable("ContainerTypes", table =>
            table.HasCheckConstraint(
                "CK_ContainerTypes_SystemFlagReserved",
                ReservedStructureSql.SystemTypeFlags));

        builder.HasKey(type => type.Id);

        builder.Property(type => type.Name)
            .IsRequired()
            .HasMaxLength(NameRules.MaxTypeNameLength)
            .UseCollation("NOCASE");

        builder.Property(type => type.IconKey)
            .HasMaxLength(TypeIconKeys.MaxLength);

        builder.Property(type => type.IsBuiltIn).IsRequired();
        builder.Property(type => type.IsSystem).IsRequired();
        builder.Property(type => type.DisplayOrder).IsRequired();

        builder.HasIndex(type => type.Name).IsUnique();
    }
}
