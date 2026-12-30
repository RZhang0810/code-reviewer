using System.Globalization;
using System.Text.Json;

namespace CodeReviewer.Webhooks;

/// <summary>Reads optional payload fields. A missing field or one of another type yields null instead of an error.</summary>
internal static class EventJson
{
    /// <summary>Nesting limit. GitLab events use fewer than ten levels.</summary>
    public const int MaxDepth = 32;

    public static JsonElement? GetObject(this JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.Object ? value : null;

    public static string? GetText(this JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out JsonElement value) || value.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        try
        {
            return value.GetString();
        }
        catch (InvalidOperationException)
        {
            // The text contains an invalid escape sequence or invalid UTF-8.
            return null;
        }
    }

    /// <summary>Returns a positive integer.</summary>
    public static long? GetId(this JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.Number
            && value.TryGetInt64(out long id)
            && id > 0
                ? id
                : null;

    public static bool IsFalse(this JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.False;

    public static bool IsFalseOrMissing(this JsonElement element, string name) =>
        !element.TryGetProperty(name, out JsonElement value)
            || value.ValueKind is JsonValueKind.False or JsonValueKind.Null;

    /// <summary>Reads ISO 8601 or the older <c>2026-01-31 08:00:00 UTC</c> format.</summary>
    public static DateTimeOffset? GetTime(this JsonElement element, string name)
    {
        if (element.GetText(name) is not string text)
        {
            return null;
        }

        string[] formats = ["yyyy-MM-dd HH:mm:ss 'UTC'", "yyyy-MM-dd HH:mm:ss zzz"];
        const DateTimeStyles Styles = DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal;
        if (DateTimeOffset.TryParseExact(text, formats, CultureInfo.InvariantCulture, Styles, out DateTimeOffset time)
            || DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, Styles, out time))
        {
            return time;
        }

        return null;
    }
}
