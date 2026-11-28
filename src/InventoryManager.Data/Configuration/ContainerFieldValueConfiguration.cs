using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ContainerFieldValueConfiguration : IEntityTypeConfiguration<ContainerFieldValue>
{
    public void Configure(EntityTypeBuilder<ContainerFieldValue> builder)
    {
        builder.ToTable("ContainerFieldValues", table =>
        {
            table.HasCheckConstraint(
                "CK_ContainerFieldValues_OneValue",
                "(\"NumberValue\" IS NULL) <> (\"TextValue\" IS NULL)");
            table.HasCheckConstraint(
                "CK_ContainerFieldValues_NotSystemOwner",
                ReservedStructureSql.NoFieldValuesOnSystemContainers);
        });

        builder.HasKey(value => value.Id);

        // At most one value per owner and field definition.
        builder.HasIndex(value => new { value.ContainerId, value.FieldDefinitionId }).IsUnique();
        builder.HasIndex(value => value.FieldDefinitionId);

        builder.HasOne(value => value.Container)
            .WithMany(container => container.FieldValues)
            .HasForeignKey(value => value.ContainerId)
            .OnDelete(DeleteBehavior.Restrict);

        builder.HasOne(value => value.FieldDefinition)
            .WithMany(definition => definition.Values)
            .HasForeignKey(value => value.FieldDefinitionId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
