using System.Text.Json;

namespace CodeReviewer.Models;

/// <summary>Reads <c>agy --output-format stream-json</c>.</summary>
internal sealed class AgyEventReader : AgentEventReader
{
    protected override void ReadEvent(JsonElement root)
    {
        switch (root.GetText("event"))
        {
            case "init":
                ReadStart(root);
                break;
            case "result" when root.GetChild("result") is { } result:
                ReadResult(result);
                break;
        }
    }

    private void ReadStart(JsonElement root)
    {
        SessionId = root.GetText("conversation_id") ?? SessionId;
        if (root.GetChild("init") is { } start)
        {
            Model = start.GetText("model") ?? Model;
            AccessMode = start.GetText("permission_mode") ?? AccessMode;
        }
    }

    private void ReadResult(JsonElement result)
    {
        // A run that fails before it opens a conversation reports an empty ID.
        SessionId = result.GetText("conversation_id") ?? SessionId;
        string? status = result.GetText("status");
        Completed = status == "SUCCESS";
        Error = Completed ? null : $"{status} {result.GetText("error")}";
        Answer = GetStructuredAnswer(result) ?? result.GetText("response");
        if (result.GetChild("usage") is { } usage)
        {
            InputTokens = usage.GetInteger("input_tokens");
            CachedInputTokens = usage.GetInteger("cache_read_tokens");
            OutputTokens = usage.GetInteger("output_tokens");
        }
    }
}
