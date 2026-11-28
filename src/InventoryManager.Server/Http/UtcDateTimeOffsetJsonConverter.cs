using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InventoryManager.Server.Http;

/// <summary>
/// Writes timestamps as ISO-8601 UTC with a trailing <c>Z</c>, and accepts any
/// ISO-8601 offset on the way in.
/// </summary>
internal sealed class UtcDateTimeOffsetJsonConverter : JsonConverter<DateTimeOffset>
{
    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("A timestamp must be an ISO-8601 string.");
        }

        string? text = reader.GetString();

        if (text is null ||
            !DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTimeOffset value))
        {
            throw new JsonException("A timestamp must be an ISO-8601 string.");
        }

        return value;
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
    }
}
