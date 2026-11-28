using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace InventoryManager.Mcp;

/// <summary>
/// One serializer configuration for tool input, output, and the generated JSON
/// schemas. Enums are names rather than numbers so a model can pass "Food" or
/// "Number" instead of guessing the ordinal.
/// </summary>
internal static class ToolJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions(JsonSerializerDefaults.Web)
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = true,
            // A misspelled member (for example expectedUpdateAt) must fail loudly
            // instead of being silently ignored, which would disable a guard.
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            // Bound the depth of parsed documents. The MCP SDK materialises the
            // whole message before this limit applies, so the transport layer
            // remains the real defence against oversized requests; this at least
            // rejects pathological nesting before tool logic runs.
            MaxDepth = 64,
            // The tool SDK calls MakeReadOnly() to cache the schema, which
            // requires an explicit resolver.
            TypeInfoResolver = new DefaultJsonTypeInfoResolver(),
        };

        options.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        return options;
    }
}
