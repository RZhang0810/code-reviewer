using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

namespace CodeReviewer.Configuration;

/// <summary>
/// Finds names in the settings file that no setting uses, repeated names and empty entries. The serializer stops at the
/// first one and does not check entries of lists, so this reports all of them together. Values are never included.
/// </summary>
internal static class SettingsFileInspector
{
    private const int MaxNameLength = 64;

    public static IReadOnlyList<string> FindProblems(JsonElement root, JsonSerializerOptions options)
    {
        List<string> problems = [];
        if (root.ValueKind == JsonValueKind.Object)
        {
            InspectObject(root, options.GetTypeInfo(typeof(ReviewerSettings)), string.Empty, problems);
        }
        else
        {
            problems.Add("the file must contain one JSON object");
        }

        return problems;
    }

    private static void Inspect(JsonElement element, JsonTypeInfo type, string path, List<string> problems)
    {
        switch (type.Kind, element.ValueKind)
        {
            case (JsonTypeInfoKind.Object, JsonValueKind.Object):
                InspectObject(element, type, path, problems);
                break;
            case (JsonTypeInfoKind.Dictionary, JsonValueKind.Object):
                InspectDictionary(element, type, path, problems);
                break;
            case (JsonTypeInfoKind.Enumerable, JsonValueKind.Array):
                InspectList(element, type, path, problems);
                break;
        }
    }

    private static void InspectObject(JsonElement element, JsonTypeInfo type, string path, List<string> problems)
    {
        HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
        foreach (JsonProperty member in element.EnumerateObject())
        {
            string memberPath = Join(path, member.Name);
            JsonPropertyInfo? setting = type.Properties.FirstOrDefault(
                candidate => string.Equals(candidate.Name, member.Name, StringComparison.OrdinalIgnoreCase));
            if (setting is null)
            {
                problems.Add($"unknown setting '{memberPath}'");
                continue;
            }

            ReportRepeated(seen, member.Name, memberPath, problems);
            Inspect(member.Value, type.Options.GetTypeInfo(setting.PropertyType), memberPath, problems);
        }
    }

    private static void InspectDictionary(JsonElement element, JsonTypeInfo type, string path, List<string> problems)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        foreach (JsonProperty member in element.EnumerateObject())
        {
            string memberPath = Join(path, member.Name);
            ReportRepeated(seen, member.Name, memberPath, problems);
            InspectEntry(member.Value, type, memberPath, problems);
        }
    }

    private static void InspectList(JsonElement element, JsonTypeInfo type, string path, List<string> problems)
    {
        int index = 0;
        foreach (JsonElement entry in element.EnumerateArray())
        {
            InspectEntry(entry, type, $"{path}[{index}]", problems);
            index++;
        }
    }

    private static void InspectEntry(JsonElement entry, JsonTypeInfo collection, string path, List<string> problems)
    {
        if (entry.ValueKind == JsonValueKind.Null)
        {
            problems.Add($"empty entry '{path}'");
        }
        else if (collection.ElementType is Type elementType)
        {
            Inspect(entry, collection.Options.GetTypeInfo(elementType), path, problems);
        }
    }

    private static void ReportRepeated(HashSet<string> seen, string name, string path, List<string> problems)
    {
        if (!seen.Add(name))
        {
            problems.Add($"'{path}' is set more than once");
        }
    }

    private static string Join(string path, string name)
    {
        string shown = name.Length <= MaxNameLength && !name.Any(char.IsControl) ? name : "(unreadable name)";
        return path.Length == 0 ? shown : $"{path}.{shown}";
    }
}
