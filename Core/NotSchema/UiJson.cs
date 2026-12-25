using System.Text.Json;
using System.Text.Json.Serialization;

namespace Not.Schema;

/// <summary>
/// JSON options for the merged UI: untyped values (styles, texts) read back as plain values (dictionaries, lists,
/// strings, longs, doubles, booleans), the same shapes the YAML files give, instead of <see cref="JsonElement"/>.
/// </summary>
public static class UiJson
{
    public static readonly JsonSerializerOptions Options = new() { Converters = { new PlainObjectConverter() } };

    public static UiDefinition Read(string json) => JsonSerializer.Deserialize<UiDefinition>(json, Options)!;

    private sealed class PlainObjectConverter : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
            => Plain(JsonElement.ParseValue(ref reader));

        private static object? Plain(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.Object => e.EnumerateObject().ToDictionary(p => p.Name, p => Plain(p.Value)),
            JsonValueKind.Array => e.EnumerateArray().Select(Plain).ToList(),
            JsonValueKind.String => e.GetString(),
            JsonValueKind.Number => e.TryGetInt64(out var n) ? (object)n : e.GetDouble(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null,
        };

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
            => JsonSerializer.Serialize(writer, value, value.GetType(), options);
    }
}
