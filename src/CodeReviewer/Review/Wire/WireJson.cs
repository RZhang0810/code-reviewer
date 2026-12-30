using System.Diagnostics.CodeAnalysis;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodeReviewer.Review.Wire;

/// <summary>Reads model answers strictly: no missing, unknown, null or loosely typed values where the schema forbids them.</summary>
internal static class WireJson
{
    public const int SchemaVersion = 1;

    private static readonly JsonSerializerOptions Strict = new(JsonDefaults.Compact)
    {
        AllowTrailingCommas = false,
        NumberHandling = JsonNumberHandling.Strict,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        RespectNullableAnnotations = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    public static bool TryRead<T>(string json, [NotNullWhen(true)] out T? value, out string problem)
        where T : class
    {
        try
        {
            value = JsonSerializer.Deserialize<T>(json, Strict);
            problem = value is null ? "The answer is null." : string.Empty;
            return value is not null;
        }
        catch (JsonException exception)
        {
            value = null;
            problem = Describe<T>(exception);
            return false;
        }
    }

    public static bool TryRead<T>(JsonElement element, [NotNullWhen(true)] out T? value, out string problem)
        where T : class => TryRead(element.GetRawText(), out value, out problem);

    /// <summary>Matches only the declared names, because the framework's own parser also accepts numbers.</summary>
    public static bool TryReadName<T>(string? text, out T value)
        where T : struct, Enum
    {
        string? name = Enum.GetNames<T>()
            .FirstOrDefault(name => string.Equals(name, text?.Trim(), StringComparison.OrdinalIgnoreCase));
        value = name is null ? default : Enum.Parse<T>(name);
        return name is not null;
    }

    /// <summary>Reads one text property without validating the rest, to name a malformed element in a correction request.</summary>
    public static string? PeekText(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(property, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static string Describe<T>(JsonException exception)
    {
        string message = exception.Message
            .Replace(typeof(T).FullName ?? typeof(T).Name, "object", StringComparison.Ordinal);
        return $"It does not match the schema: {message}";
    }
}
