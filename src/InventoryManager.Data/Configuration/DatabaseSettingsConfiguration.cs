using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// Per-database configuration stored as a single row (<c>Id = 1</c>).
/// Currently tracks the database's default inventory profile key.
/// </summary>
internal sealed class DatabaseSettingsConfiguration : IEntityTypeConfiguration<DatabaseSettings>
{
    public void Configure(EntityTypeBuilder<DatabaseSettings> builder)
    {
        builder.ToTable("DatabaseSettings", table =>
        {
            table.HasCheckConstraint(
                "CK_DatabaseSettings_SingleRow",
                $"\"Id\" = {DatabaseSettings.SingletonId}");
            table.HasCheckConstraint(
                "CK_DatabaseSettings_DefaultProfileKey",
                $"length(\"DefaultProfileKey\") BETWEEN 1 AND {DatabaseSettings.MaxProfileKeyLength} " +
                "AND \"DefaultProfileKey\" NOT GLOB '*[^a-z0-9-]*' " +
                "AND substr(\"DefaultProfileKey\", 1, 1) <> '-' " +
                "AND substr(\"DefaultProfileKey\", length(\"DefaultProfileKey\"), 1) <> '-'");
        });

        builder.HasKey(settings => settings.Id);

        builder.Property(settings => settings.Id)
            .ValueGeneratedNever();

        builder.Property(settings => settings.DefaultProfileKey)
            .IsRequired()
            .HasMaxLength(DatabaseSettings.MaxProfileKeyLength);

        builder.Property(settings => settings.UpdatedAt)
            .IsRequired();
    }
}
