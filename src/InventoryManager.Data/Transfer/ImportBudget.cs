using System.Text;
using System.Text.Json;
using InventoryManager.Core.Errors;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// Counts records and cumulative string bytes while a source is read. Both
/// checks fail with a stable message before the import document can grow past
/// its documented budget.
/// </summary>
internal sealed class ImportBudget
{
    private readonly ImportLimits _limits;
    private int _records;
    private long _textBytes;
    private long _attachmentBytes;

    public ImportBudget(ImportLimits limits)
    {
        _limits = limits;
    }

    public void CountRecord(int line)
    {
        _records++;

        if (_records > _limits.MaxRecords)
        {
            throw new ImportException(
                $"The source contains more than {_limits.MaxRecords} records, which exceeds the import limit.",
                line);
        }
    }

    public void CountText(string? text, int line)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        _textBytes += Encoding.UTF8.GetByteCount(text);

        if (_textBytes > _limits.MaxCumulativeTextBytes)
        {
            throw new ImportException(
                $"The source contains more than {_limits.TextBudgetText} of text, which exceeds the import limit.",
                line);
        }
    }

    /// <summary>
    /// Counts decoded attachment bytes. The default budget matches the runtime
    /// database-wide cap, so an import cannot create data the app would refuse.
    /// </summary>
    public void CountAttachmentBytes(long bytes, int line)
    {
        _attachmentBytes += bytes;

        if (_attachmentBytes > _limits.MaxAttachmentBytes)
        {
            throw new ImportException(
                $"The source contains more than {_limits.AttachmentBudgetText} of attachments, " +
                "which exceeds the import limit.",
                line);
        }
    }

    /// <summary>Counts every string value in a parsed JSON record.</summary>
    public void CountJsonText(JsonElement element, int line)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                CountText(element.GetString(), line);
                break;

            case JsonValueKind.Object:
                foreach (JsonProperty property in element.EnumerateObject())
                {
                    CountJsonText(property.Value, line);
                }

                break;

            case JsonValueKind.Array:
                foreach (JsonElement item in element.EnumerateArray())
                {
                    CountJsonText(item, line);
                }

                break;
        }
    }

    /// <summary>
    /// Counts the text carried by a fully materialised document. Used by the
    /// external reader, whose file-size and row caps already bound allocation.
    /// </summary>
    public void EnsureDocumentFits(ImportDocument document)
    {
        foreach (ImportedContainerType type in document.ContainerTypes)
        {
            CountText(type.Name, type.Line);
        }

        foreach (ImportedItemType type in document.ItemTypes)
        {
            CountText(type.Name, type.Line);
        }

        foreach (ImportedContainerFieldDefinition definition in document.ContainerFieldDefinitions)
        {
            CountText(definition.Name, definition.Line);
            CountText(definition.HelpText, definition.Line);
        }

        foreach (ImportedItemFieldDefinition definition in document.ItemFieldDefinitions)
        {
            CountText(definition.Name, definition.Line);
            CountText(definition.HelpText, definition.Line);
        }

        foreach (ImportedContainer container in document.Containers)
        {
            CountText(container.Name, container.Line);
        }

        foreach (ImportedItemNote note in document.ItemNotes)
        {
            CountText(note.Text, note.Line);
        }

        foreach (ImportedItemListEntry item in document.ItemListEntries)
        {
            CountText(item.Text, item.Line);
        }

        foreach (ImportedItem item in document.Items)
        {
            CountText(item.Name, item.Line);
        }

        foreach (ImportedContainerFieldValue value in document.ContainerFieldValues)
        {
            CountText(value.TextValue, value.Line);
        }

        foreach (ImportedItemFieldValue value in document.ItemFieldValues)
        {
            CountText(value.TextValue, value.Line);
        }

        foreach (ImportedItemAttachment attachment in document.ItemAttachments)
        {
            CountText(attachment.FileName, attachment.Line);
            CountText(attachment.ContentType, attachment.Line);

            if (attachment.Content is byte[] content)
            {
                CountAttachmentBytes(content.LongLength, attachment.Line);
            }
        }
    }
}
