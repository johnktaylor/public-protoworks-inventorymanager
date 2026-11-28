using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InventoryManager.Data.Transfer;

/// <summary>
/// Writes timestamps as UTC ISO-8601 with a trailing <c>Z</c> and reads any
/// ISO-8601 offset, normalising to UTC. The format is part of the JSONL
/// contract, so it is explicit rather than relying on serializer defaults.
/// </summary>
internal sealed class UtcDateTimeOffsetConverter : JsonConverter<DateTimeOffset>
{
    private const string Format = "yyyy-MM-dd'T'HH:mm:ss.fffffff'Z'";

    public override DateTimeOffset Read(
        ref Utf8JsonReader reader,
        Type typeToConvert,
        JsonSerializerOptions options)
    {
        string? text = reader.GetString();
        if (text is null)
        {
            throw new JsonException("Expected a UTC ISO-8601 timestamp.");
        }

        if (!DateTimeOffset.TryParse(
                text,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset value))
        {
            throw new JsonException("The timestamp is not valid ISO-8601.");
        }

        return value.ToUniversalTime();
    }

    public override void Write(
        Utf8JsonWriter writer,
        DateTimeOffset value,
        JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture));
    }
}
