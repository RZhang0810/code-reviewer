using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodeReviewer.Persistence;

/// <summary>JSON columns in the shared compact contract.</summary>
internal static class StoredJson
{
    // Null values are written, because a required member that may be null, such as the conflict state of a merge request
    // that GitLab is still checking, would otherwise be missing and make the stored row unreadable.
    private static readonly JsonSerializerOptions WriteOptions = new(JsonDefaults.Compact)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.Never
    };

    public static string Write<T>(T value) => JsonSerializer.Serialize(value, WriteOptions);

    public static T Read<T>(string json)
        where T : class =>
        JsonSerializer.Deserialize<T>(json, JsonDefaults.Compact)
        ?? throw new InvalidDataException("The stored JSON is empty.");
}
