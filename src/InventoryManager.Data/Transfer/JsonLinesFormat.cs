using System.Text.Json;
using System.Text.Json.Serialization;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// The on-disk contract for JSON Lines exchange. Bump
/// <see cref="FormatVersion"/> when the record shape changes, and update the
/// reader, the docs, and the round-trip tests together.
/// </summary>
internal static class JsonLinesFormat
{
    public const int FormatVersion = 5;

    public const int MinimumFormatVersion = 1;

    /// <summary>
    /// The first version that carries Note, List, and Attachment items as ordinary
    /// item records. Kept separate from <see cref="FormatVersion"/> so a later bump
    /// does not silently change which files carry item content.
    /// </summary>
    public const int FirstItemContentVersion = 4;

    public static bool IsSupportedVersion(int version) =>
        version is >= MinimumFormatVersion and <= FormatVersion;

    /// <summary>Guards against a malicious or corrupt line consuming all memory.</summary>
    public const int MaxLineLength = 1024 * 1024;

    public const int MaxJsonDepth = 32;

    public static JsonSerializerOptions SerializerOptions { get; } = CreateOptions();

    /// <summary>
    /// Members that must be present and non-null on each record. Optional
    /// nullable members (parent ids, dates, help text, type icons, and the
    /// unused value shape) are deliberately absent from these lists.
    /// </summary>
    public static IReadOnlyDictionary<string, string[]> RequiredMembers { get; } =
        new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            [JsonRecordTypes.Manifest] = ["formatVersion", "exportedAt", "appVersion"],
            [JsonRecordTypes.ContainerType] = ["id", "name", "isBuiltIn", "isSystem", "displayOrder"],
            [JsonRecordTypes.ItemType] = ["id", "name", "kind", "isBuiltIn", "displayOrder"],
            [JsonRecordTypes.ContainerFieldDefinition] =
                ["id", "containerTypeId", "name", "fieldType", "isRequired", "displayOrder"],
            [JsonRecordTypes.ItemFieldDefinition] =
                ["id", "itemTypeId", "name", "fieldType", "isRequired", "displayOrder"],
            [JsonRecordTypes.Container] = ["id", "name", "containerTypeId", "createdAt", "updatedAt"],
            [JsonRecordTypes.ContainerListItem] =
                ["id", "containerId", "text", "isChecked", "displayOrder"],
            [JsonRecordTypes.ItemNote] = ["itemId"],
            [JsonRecordTypes.ItemListEntry] =
                ["id", "itemId", "text", "isChecked", "displayOrder"],
            [JsonRecordTypes.Item] =
                ["id", "name", "itemTypeId", "containerId", "quantity", "createdAt", "updatedAt"],
            [JsonRecordTypes.ContainerFieldValue] = ["id", "containerId", "fieldDefinitionId"],
            [JsonRecordTypes.ItemFieldValue] = ["id", "itemId", "fieldDefinitionId"],
            [JsonRecordTypes.ItemAttachment] =
                ["itemId", "fileName", "length", "sha256"],
            [JsonRecordTypes.ItemAttachmentChunk] =
                ["attachmentId", "sequence", "contentBase64"],
            [JsonRecordTypes.ContainerAttachment] =
                ["id", "containerId", "fileName", "length", "sha256"],
            [JsonRecordTypes.ContainerAttachmentChunk] =
                ["attachmentId", "sequence", "contentBase64"],
        };

    private static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = false,
            // Unknown or misspelled members are rejected so a typo cannot silently
            // drop a value. Older files never carry a member this build does not
            // know, so this only catches genuinely malformed input.
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };

        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        options.Converters.Add(new UtcDateTimeOffsetConverter());
        return options;
    }
}

/// <summary>Values of the <c>recordType</c> discriminator.</summary>
internal static class JsonRecordTypes
{
    public const string Manifest = "manifest";
    public const string ContainerType = "containerType";
    public const string ItemType = "itemType";
    public const string ContainerFieldDefinition = "containerFieldDefinition";
    public const string ItemFieldDefinition = "itemFieldDefinition";
    public const string Container = "container";

    // Version 3 container-owned content. Still read for compatibility, converted
    // into Note, List, and Attachment items on import.
    public const string ContainerListItem = "containerListItem";
    public const string ContainerAttachment = "containerAttachment";
    public const string ContainerAttachmentChunk = "containerAttachmentChunk";

    public const string ItemNote = "itemNote";
    public const string ItemListEntry = "itemListEntry";
    public const string Item = "item";
    public const string ContainerFieldValue = "containerFieldValue";
    public const string ItemFieldValue = "itemFieldValue";
    public const string ItemAttachment = "itemAttachment";
    public const string ItemAttachmentChunk = "itemAttachmentChunk";
}
