using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// Web users are rows in each inventory database. The name column uses SQLite's
/// NOCASE collation and a unique index so the database rejects an ASCII-case
/// duplicate even if two writers race. NOCASE folds ASCII letters only, so the
/// service also compares NFC-normalised names with
/// <see cref="StringComparison.OrdinalIgnoreCase"/> for non-ASCII names. The
/// password hash is opaque and never leaves the data layer.
/// </summary>
internal sealed class AppUserConfiguration : IEntityTypeConfiguration<AppUser>
{
    public void Configure(EntityTypeBuilder<AppUser> builder)
    {
        builder.ToTable("AppUsers", table =>
        {
            table.HasCheckConstraint(
                "CK_AppUsers_UserNameLength",
                $"length(trim(\"UserName\")) BETWEEN 1 AND {NameRules.MaxUserNameLength}");
            table.HasCheckConstraint(
                "CK_AppUsers_PasswordHashLength",
                "length(\"PasswordHash\") > 0");
        });

        builder.HasKey(user => user.Id);

        builder.Property(user => user.UserName)
            .IsRequired()
            .HasMaxLength(NameRules.MaxUserNameLength)
            .UseCollation("NOCASE");

        builder.Property(user => user.PasswordHash)
            .IsRequired()
            .HasMaxLength(512);

        builder.Property(user => user.CreatedAt).IsRequired();
        builder.Property(user => user.UpdatedAt).IsRequired();

        builder.HasIndex(user => user.UserName).IsUnique();
    }
}
