using InventoryManager.Core.Domain;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace InventoryManager.Data.Configuration;

/// <summary>
/// The text of a Note item. The primary key is the owning item's id, so a Note
/// item owns at most one row and the row cascades when the item is deleted.
/// The type-kind ownership rule (only a Note item may have a row) cannot be a
/// CHECK constraint because it spans tables; the service enforces it.
/// </summary>
internal sealed class ItemNoteConfiguration : IEntityTypeConfiguration<ItemNote>
{
    public void Configure(EntityTypeBuilder<ItemNote> builder)
    {
        builder.ToTable("ItemNotes", table =>
            table.HasCheckConstraint(
                "CK_ItemNotes_TextLength",
                $"\"Text\" IS NULL OR length(\"Text\") <= {ItemContentRules.MaxNotesLength}"));

        builder.HasKey(note => note.ItemId);

        builder.Property(note => note.CreatedAt).IsRequired();
        builder.Property(note => note.UpdatedAt).IsRequired();

        builder.HasOne(note => note.Item)
            .WithOne(item => item.Note)
            .HasForeignKey<ItemNote>(note => note.ItemId)
            .IsRequired()
            .OnDelete(DeleteBehavior.Cascade);
    }
}
