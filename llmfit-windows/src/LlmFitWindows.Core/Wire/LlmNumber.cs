using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LlmFitWindows.Core.Wire;

/// <summary>
/// A number exactly as llmfit printed it. <see cref="Text"/> is the JSON token unchanged (<c>100.0</c> stays
/// <c>100.0</c>, <c>17.98202751159668</c> keeps every digit), so a page shows llmfit's number, never a rounded or
/// reformatted one. <see cref="Value"/> is for sorting and charts only. A missing number is a null
/// <c>LlmNumber?</c>; pages show "-" for it (<see cref="Show(LlmNumber?)"/>).
/// </summary>
[JsonConverter(typeof(LlmNumberConverter))]
public readonly record struct LlmNumber
{
    public LlmNumber(string text)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        Text = text;
    }

    /// <summary>The number as llmfit printed it.</summary>
    public string Text { get; }

    /// <summary>The value as a double, for sorting and plotting only. Never display this.</summary>
    public double Value => double.Parse(Text, NumberStyles.Float, CultureInfo.InvariantCulture);

    /// <summary>The value as a whole number, for counts. Null if llmfit printed a fraction.</summary>
    public long? AsLong => long.TryParse(Text, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v) ? v : null;

    public override string ToString() => Text;

    /// <summary>The number as printed, or "-" when llmfit gave none.</summary>
    public static string Show(LlmNumber? n) => n?.Text ?? Missing;

    /// <summary>What a page shows for a value llmfit did not give.</summary>
    public const string Missing = "-";
}

/// <summary>Reads a JSON number token as its raw text. Also accepts a numeric string (never seen from llmfit,
/// kept for tolerance). Works while the serializer streams, including tokens split across buffers.</summary>
public sealed class LlmNumberConverter : JsonConverter<LlmNumber>
{
    public override LlmNumber Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.Number:
            {
                var text = reader.HasValueSequence
                    ? Encoding.UTF8.GetString(reader.ValueSequence)
                    : Encoding.UTF8.GetString(reader.ValueSpan);
                return new LlmNumber(text);
            }
            case JsonTokenType.String:
            {
                var s = reader.GetString();
                if (s is not null && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                    return new LlmNumber(s.Trim());
                throw new JsonException($"Expected a number, got the string \"{s}\".");
            }
            default:
                throw new JsonException($"Expected a number, got {reader.TokenType}.");
        }
    }

    public override void Write(Utf8JsonWriter writer, LlmNumber value, JsonSerializerOptions options) =>
        writer.WriteRawValue(value.Text, skipInputValidation: false);
}
