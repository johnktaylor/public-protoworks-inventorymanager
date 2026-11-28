using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

internal sealed class ContainerFieldDefinitionConfiguration : IEntityTypeConfiguration<ContainerFieldDefinition>
{
    public void Configure(EntityTypeBuilder<ContainerFieldDefinition> builder)
    {
        builder.ToTable("ContainerFieldDefinitions", table =>
        {
            table.HasCheckConstraint(
                "CK_ContainerFieldDefinitions_NotSystemType",
                ReservedStructureSql.NoFieldDefinitionsOnSystemTypes);
            table.HasCheckConstraint(
                "CK_ContainerFieldDefinitions_FieldType",
                "FieldType IN ('Number', 'String', 'Text')");
        });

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

        // A display name is unique within its type, case-insensitively.
        builder.HasIndex(definition => new { definition.ContainerTypeId, definition.Name }).IsUnique();

        builder.HasOne(definition => definition.ContainerType)
            .WithMany(type => type.FieldDefinitions)
            .HasForeignKey(definition => definition.ContainerTypeId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}
