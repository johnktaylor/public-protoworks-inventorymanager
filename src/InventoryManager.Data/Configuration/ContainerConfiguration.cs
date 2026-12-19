using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ContainerConfiguration : IEntityTypeConfiguration<Container>
{
    public void Configure(EntityTypeBuilder<Container> builder)
    {
        builder.ToTable("Containers", table =>
        {
            table.HasCheckConstraint(
                "CK_Containers_NotSelfParented",
                "\"ParentContainerId\" IS NULL OR \"ParentContainerId\" <> \"Id\"");
            table.HasCheckConstraint(
                "CK_Containers_OnlyRootParentless",
                ReservedStructureSql.OnlyRootParentless);
            table.HasCheckConstraint(
                "CK_Containers_RootHasNoParent",
                ReservedStructureSql.RootHasNoParent);
            table.HasCheckConstraint(
                "CK_Containers_ReservedTypes",
                ReservedStructureSql.ContainerTypeFlags);
            table.HasCheckConstraint(
                "CK_Containers_ReservedPositions",
                ReservedStructureSql.ReservedPositions);
            table.HasCheckConstraint(
                "CK_Containers_VirtualGroupingMode",
                "\"VirtualGroupingMode\" IN ('Inherit', 'Enabled', 'Disabled')");
            table.HasCheckConstraint(
                "CK_Containers_ItemSortField",
                "\"ItemSortField\" IN ('Inherit', 'Name', 'ExpiryDate', 'MaintenanceDate')");
            table.HasCheckConstraint(
                "CK_Containers_ItemSortDirection",
                "\"ItemSortDirection\" IN ('Inherit', 'Ascending', 'Descending')");
        });

        builder.HasKey(container => container.Id);

        builder.Property(container => container.Name)
            .IsRequired()
            .HasMaxLength(NameRules.MaxNodeNameLength);

        builder.Property(container => container.VirtualGroupingMode)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired()
            .HasDefaultValue(VirtualGroupingMode.Inherit);

        builder.Property(container => container.ItemSortField)
            .HasConversion<string>()
            .HasMaxLength(20)
            .IsRequired()
            .HasDefaultValue(ContainerItemSortField.Inherit);

        builder.Property(container => container.ItemSortDirection)
            .HasConversion<string>()
            .HasMaxLength(16)
            .IsRequired()
            .HasDefaultValue(ContainerSortDirection.Inherit);

        builder.Property(container => container.CreatedAt).IsRequired();
        builder.Property(container => container.UpdatedAt).IsRequired();

        builder.HasIndex(container => container.ParentContainerId);
        builder.HasIndex(container => container.ContainerTypeId);

        builder.HasOne(container => container.Parent)
            .WithMany()
            .HasForeignKey(container => container.ParentContainerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(container => container.ContainerType)
            .WithMany()
            .HasForeignKey(container => container.ContainerTypeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
