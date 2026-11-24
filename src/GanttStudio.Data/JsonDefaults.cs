using System.Text.Json;
using System.Text.Json.Serialization;
using GanttStudio.Core.Model;

namespace GanttStudio.Data;

/// <summary>Shared JSON options (colours as hex strings, enums as names).</summary>
public static class JsonDefaults
{
    public static readonly JsonSerializerOptions Options = Create();

    private static JsonSerializerOptions Create()
    {
        var o = new JsonSerializerOptions
        {
            WriteIndented = false,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
        };
        o.Converters.Add(new RgbColorConverter());
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    private sealed class RgbColorConverter : JsonConverter<RgbColor>
    {
        public override RgbColor Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var s = reader.GetString();
            return RgbColor.TryParse(s, out var c) ? c : throw new JsonException($"Invalid colour '{s}'.");
        }

        public override void Write(Utf8JsonWriter writer, RgbColor value, JsonSerializerOptions options) =>
            writer.WriteStringValue(value.ToHex());
    }
}
