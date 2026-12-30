using System.Text.Json;

namespace CodeReviewer.Models;

/// <summary>
/// Checks the two rules that OpenAI's strict structured outputs add to JSON Schema: every object forbids additional
/// properties and lists all of its properties as required. The provider rejects any other schema only after the turn
/// has started, so the check runs before the CLI does.
/// </summary>
internal static class StrictSchema
{
    /// <summary>Returns a description of the first violation, or null when the schema follows the rules.</summary>
    public static string? FindViolation(JsonElement schema) => FindViolation(schema, "$");

    private static string? FindViolation(JsonElement node, string path)
    {
        if (node.ValueKind == JsonValueKind.Array)
        {
            return node.EnumerateArray()
                .Select((item, index) => FindViolation(item, $"{path}[{index}]"))
                .FirstOrDefault(violation => violation is not null);
        }

        if (node.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return FindObjectViolation(node, path) ?? FindNestedViolation(node, path);
    }

    private static string? FindObjectViolation(JsonElement node, string path)
    {
        JsonElement? properties = node.GetChild("properties");
        if (properties is null && node.GetText("type") != "object")
        {
            return null;
        }

        if (node.GetChild("additionalProperties") is not { ValueKind: JsonValueKind.False })
        {
            return $"{path} must set additionalProperties to false";
        }

        return properties is { ValueKind: JsonValueKind.Object } members ? FindOptionalProperty(node, members, path) : null;
    }

    private static string? FindOptionalProperty(JsonElement node, JsonElement properties, string path)
    {
        HashSet<string> required = node.GetChild("required") is { ValueKind: JsonValueKind.Array } names
            ? names.EnumerateArray().Select(name => name.ToString()).ToHashSet(StringComparer.Ordinal)
            : [];
        string? missing = properties.EnumerateObject()
            .Select(property => property.Name)
            .FirstOrDefault(name => !required.Contains(name));
        return missing is null ? null : $"{path} must list '{missing}' as required";
    }

    private static string? FindNestedViolation(JsonElement node, string path)
    {
        foreach (JsonProperty property in node.EnumerateObject())
        {
            // A property may itself be called "properties" or "required", so descend by schema keyword.
            string? violation = property.Name switch
            {
                "properties" or "$defs" or "definitions" => FindMemberViolation(property.Value, $"{path}.{property.Name}"),
                "items" or "anyOf" or "allOf" or "oneOf" => FindViolation(property.Value, $"{path}.{property.Name}"),
                _ => null
            };
            if (violation is not null)
            {
                return violation;
            }
        }

        return null;
    }

    private static string? FindMemberViolation(JsonElement members, string path)
    {
        if (members.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        return members.EnumerateObject()
            .Select(member => FindViolation(member.Value, $"{path}.{member.Name}"))
            .FirstOrDefault(violation => violation is not null);
    }
}
