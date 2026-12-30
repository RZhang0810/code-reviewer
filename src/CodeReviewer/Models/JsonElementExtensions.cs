using System.Text.Json;

namespace CodeReviewer.Models;

/// <summary>Tolerant reads for CLI events, whose shape can change between versions. A wrong type reads as missing.</summary>
internal static class JsonElementExtensions
{
    public static JsonElement? GetChild(this JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(name, out JsonElement value)
            || value.ValueKind == JsonValueKind.Null)
        {
            return null;
        }

        return value;
    }

    /// <summary>Returns a non-blank string value.</summary>
    public static string? GetText(this JsonElement element, string name)
    {
        if (element.GetChild(name) is not { ValueKind: JsonValueKind.String } value)
        {
            return null;
        }

        string? text = value.GetString();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    public static long? GetInteger(this JsonElement element, string name)
    {
        return element.GetChild(name) is { ValueKind: JsonValueKind.Number } value && value.TryGetInt64(out long number)
            ? number
            : null;
    }

    public static bool IsTrue(this JsonElement element, string name) =>
        element.GetChild(name) is { ValueKind: JsonValueKind.True };
}
