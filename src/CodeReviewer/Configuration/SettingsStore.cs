using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodeReviewer.Configuration;

/// <summary>Keeps the settings in one JSON file under the data directory.</summary>
internal sealed class SettingsStore(AppPaths paths) : ISettingsStore
{
    private const int MaxFileBytes = 4 * 1024 * 1024;

    private static readonly JsonSerializerOptions FileOptions = CreateFileOptions();

    private static readonly JsonDocumentOptions DocumentOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip
    };

    public ReviewerSettings Load()
    {
        byte[] content;
        try
        {
            content = PrivateStorage.ReadAllBytes(paths.SettingsFile, MaxFileBytes);
        }
        catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
        {
            return new ReviewerSettings();
        }

        return Parse(WithoutByteOrderMark(content));
    }

    public void Save(ReviewerSettings settings)
    {
        byte[] content = JsonSerializer.SerializeToUtf8Bytes(settings, FileOptions);
        PrivateStorage.CreateDirectory(paths.DataDirectory);
        PrivateStorage.WriteAtomically(paths.SettingsFile, content);
    }

    public IReadOnlyList<SettingsProblem> Validate(ReviewerSettings settings) => new SettingsValidator(settings).Validate();

    private static ReviewerSettings Parse(ReadOnlyMemory<byte> content)
    {
        InspectNames(content);
        try
        {
            return JsonSerializer.Deserialize<ReviewerSettings>(content.Span, FileOptions)
                ?? throw new InvalidDataException("The settings file is empty.");
        }
        catch (JsonException exception)
        {
            // The serializer's message can quote file content, so only the position is passed on.
            string setting = exception.Path is { Length: > 2 } path ? $" in '{path[2..]}'" : string.Empty;
            throw new InvalidDataException(
                $"The settings file has a missing or invalid value{setting}{DescribePosition(exception)}.");
        }
    }

    private static void InspectNames(ReadOnlyMemory<byte> content)
    {
        IReadOnlyList<string> problems;
        try
        {
            using JsonDocument document = JsonDocument.Parse(content, DocumentOptions);
            problems = SettingsFileInspector.FindProblems(document.RootElement, FileOptions);
        }
        catch (JsonException exception)
        {
            throw new InvalidDataException(
                $"The settings file is not valid UTF-8 JSON{DescribePosition(exception)}.");
        }

        if (problems.Count > 0)
        {
            throw new InvalidDataException(
                $"The settings file has mistakes: {string.Join("; ", problems)}. Check the spelling of setting names.");
        }
    }

    private static string DescribePosition(JsonException exception) =>
        exception.LineNumber is long line ? $" (line {line + 1})" : string.Empty;

    private static ReadOnlyMemory<byte> WithoutByteOrderMark(byte[] content) =>
        content.AsSpan().StartsWith("\uFEFF"u8) ? content.AsMemory(3) : content;

    private static JsonSerializerOptions CreateFileOptions()
    {
        JsonSerializerOptions options = new(JsonDefaults.Indented)
        {
            // Collections in the file replace the defaults. Merging would silently keep agents or users that were removed.
            PreferredObjectCreationHandling = JsonObjectCreationHandling.Replace,

            // A misspelled policy setting must fail instead of being ignored.
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
            AllowDuplicateProperties = false,
            RespectNullableAnnotations = true
        };
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}
