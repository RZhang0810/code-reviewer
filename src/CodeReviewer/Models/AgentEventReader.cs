using System.Text.Json;

namespace CodeReviewer.Models;

/// <summary>
/// Collects the facts of one turn from a CLI's JSON lines. Unknown events, text that is not JSON and a partial last
/// line are ignored, so a missing final event is the only sign of an incomplete run.
/// </summary>
internal abstract class AgentEventReader
{
    private static readonly JsonDocumentOptions Options = new() { MaxDepth = 256 };

    /// <summary>Latest native session ID that the CLI reported for this turn.</summary>
    public string? SessionId { get; protected set; }

    /// <summary>Latest model that the CLI reported for the main conversation.</summary>
    public string? Model { get; protected set; }
    public string? Effort { get; protected set; }
    public long? ContextWindow { get; protected set; }
    public string? AccessMode { get; protected set; }

    /// <summary>True only after the CLI reported a successful end of the turn.</summary>
    public bool Completed { get; protected set; }

    /// <summary>Final answer as text or as raw JSON. Untrusted.</summary>
    public string? Answer { get; protected set; }

    /// <summary>Raw failure text and codes from the CLI, for classification and the local log only.</summary>
    public string? Error { get; protected set; }
    public long? InputTokens { get; protected set; }
    public long? CachedInputTokens { get; protected set; }
    public long? OutputTokens { get; protected set; }

    public void Read(string line)
    {
        if (!line.AsSpan().TrimStart().StartsWith("{"))
        {
            return;
        }

        try
        {
            using JsonDocument document = JsonDocument.Parse(line, Options);
            ReadEvent(document.RootElement);
        }
        catch (JsonException)
        {
            // A process that was stopped can leave half a line behind.
        }
    }

    protected abstract void ReadEvent(JsonElement root);

    /// <summary>Returns the raw JSON of a structured answer, or null when it is missing or not an object.</summary>
    protected static string? GetStructuredAnswer(JsonElement result) =>
        result.GetChild("structured_output") is { ValueKind: JsonValueKind.Object } answer
            ? answer.GetRawText()
            : null;
}
