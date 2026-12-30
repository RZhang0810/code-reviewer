using System.Text.Json;

namespace CodeReviewer.Webhooks;

/// <summary>
/// Reads the top-level <c>project.id</c> without building a document. It runs before verification to pick a candidate
/// project, so anything ambiguous counts as unreadable: duplicate properties, deep nesting, other number formats and
/// trailing content.
/// </summary>
internal static class ProjectIdScanner
{
    public static bool TryRead(ReadOnlySpan<byte> body, out long projectId)
    {
        try
        {
            Utf8JsonReader reader = new(body, new JsonReaderOptions { MaxDepth = EventJson.MaxDepth });
            return TryReadRoot(ref reader, out projectId);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            projectId = 0;
            return false;
        }
    }

    private static bool TryReadRoot(ref Utf8JsonReader reader, out long projectId)
    {
        projectId = 0;
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
        {
            return false;
        }

        bool found = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool isProject = reader.ValueTextEquals("project"u8);
            reader.Read();
            if (!isProject)
            {
                reader.Skip();
                continue;
            }

            if (found || !TryReadProject(ref reader, out projectId))
            {
                return false;
            }

            found = true;
        }

        // Reading once more makes the reader reject content after the document.
        return found && !reader.Read();
    }

    private static bool TryReadProject(ref Utf8JsonReader reader, out long projectId)
    {
        projectId = 0;
        if (reader.TokenType != JsonTokenType.StartObject)
        {
            return false;
        }

        bool found = false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool isId = reader.ValueTextEquals("id"u8);
            reader.Read();
            if (!isId)
            {
                reader.Skip();
                continue;
            }

            if (found
                || reader.TokenType != JsonTokenType.Number
                || !reader.TryGetInt64(out projectId)
                || projectId <= 0)
            {
                return false;
            }

            found = true;
        }

        return found;
    }
}
