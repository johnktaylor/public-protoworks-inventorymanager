using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// File content of an Attachment item. The primary key is the owning item's id,
/// so an Attachment item owns at most one row and deleting the item deletes its
/// bytes. The type-kind ownership rule is enforced by the service.
/// </summary>
internal sealed class ItemAttachmentConfiguration : IEntityTypeConfiguration<ItemAttachment>
{
    public void Configure(EntityTypeBuilder<ItemAttachment> builder)
    {
        builder.ToTable("ItemAttachments", table =>
        {
            table.HasCheckConstraint(
                "CK_ItemAttachments_Length",
                $"\"Length\" > 0 AND \"Length\" <= {ItemContentRules.MaxAttachmentBytes}");
            table.HasCheckConstraint(
                "CK_ItemAttachments_Sha256Length",
                "length(\"Sha256\") = 64");
        });

        builder.HasKey(attachment => attachment.ItemId);

        builder.Property(attachment => attachment.FileName)
            .IsRequired()
            .HasMaxLength(ItemContentRules.MaxAttachmentFileNameLength);

        builder.Property(attachment => attachment.ContentType)
            .HasMaxLength(ItemContentRules.MaxAttachmentContentTypeLength);

        builder.Property(attachment => attachment.Sha256)
            .IsRequired()
            .HasMaxLength(64);

        builder.Property(attachment => attachment.Content)
            .IsRequired();

        builder.Property(attachment => attachment.CreatedAt).IsRequired();

        builder.HasOne(attachment => attachment.Item)
            .WithOne(item => item.Attachment)
            .HasForeignKey<ItemAttachment>(attachment => attachment.ItemId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
    }
}
