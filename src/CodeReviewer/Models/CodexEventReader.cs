using System.Text.Json;

namespace CodeReviewer.Models;

/// <summary>Reads <c>codex exec --json</c>. This stream does not report the model, effort, context window or access mode.</summary>
internal sealed class CodexEventReader : AgentEventReader
{
    private const string ReroutePrefix = "model rerouted: ";
    private const string RerouteArrow = " -> ";

    protected override void ReadEvent(JsonElement root)
    {
        switch (root.GetText("type"))
        {
            case "thread.started":
                SessionId = root.GetText("thread_id") ?? SessionId;
                break;
            case "item.completed" when root.GetChild("item") is { } item:
                ReadItem(item);
                break;
            case "turn.completed":
                Completed = true;
                Error = null;
                ReadUsage(root);
                break;
            case "turn.failed":
                Completed = false;
                Error = DescribeError(root.GetChild("error"));
                break;
            case "error":
                // The CLI may still retry. Without a later turn.completed event this stays the reason for the failure.
                Error = DescribeError(root);
                break;
        }
    }

    private void ReadItem(JsonElement item)
    {
        switch (item.GetText("type"))
        {
            case "agent_message" when item.GetText("phase") != "commentary":
                Answer = item.GetText("text") ?? Answer;
                break;
            case "error" when item.GetText("message") is { } message:
                ReadReroute(message);
                break;
        }
    }

    /// <summary>The CLI announces a model substitution only as text: <c>model rerouted: a -> b (reason)</c>.</summary>
    private void ReadReroute(string message)
    {
        int arrow = message.IndexOf(RerouteArrow, StringComparison.Ordinal);
        if (message.StartsWith(ReroutePrefix, StringComparison.Ordinal) && arrow > 0)
        {
            string target = message[(arrow + RerouteArrow.Length)..];
            Model = target.Split(' ', 2)[0];
        }
    }

    private void ReadUsage(JsonElement root)
    {
        if (root.GetChild("usage") is { } usage)
        {
            InputTokens = usage.GetInteger("input_tokens");
            CachedInputTokens = usage.GetInteger("cached_input_tokens");
            OutputTokens = usage.GetInteger("output_tokens");
        }
    }

    private static string DescribeError(JsonElement? error) =>
        $"{error?.GetChild("codexErrorInfo")} {error?.GetText("message") ?? "turn failed"}";
}
