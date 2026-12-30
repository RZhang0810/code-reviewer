using System.Text.Json;

namespace CodeReviewer.Models;

/// <summary>Reads <c>claude -p --output-format stream-json</c>.</summary>
internal sealed class ClaudeEventReader : AgentEventReader
{
    private bool _hasStructuredAnswer;
    private string? _requestError;

    protected override void ReadEvent(JsonElement root)
    {
        switch (root.GetText("type"))
        {
            case "system":
                ReadSystem(root);
                break;
            case "assistant" when root.GetChild("parent_tool_use_id") is null:
                ReadMessage(root);
                break;
            case "result":
                ReadResult(root);
                break;
        }
    }

    private void ReadSystem(JsonElement root)
    {
        switch (root.GetText("subtype"))
        {
            case "init":
                SessionId = root.GetText("session_id") ?? SessionId;
                Model = root.GetText("model") ?? Model;
                Effort = root.GetText("effort") ?? Effort;
                AccessMode = root.GetText("permissionMode") ?? AccessMode;
                break;
            case "model_refusal_fallback":
                Model = root.GetText("fallback_model") ?? Model;
                break;
        }
    }

    private void ReadMessage(JsonElement root)
    {
        _requestError = root.GetText("error") ?? _requestError;
        string? model = root.GetChild("message")?.GetText("model");

        // Error messages written by the CLI itself use a placeholder such as <synthetic>.
        if (model is not null && !model.StartsWith('<'))
        {
            Model = model;
        }
    }

    /// <summary>A finished background task can add another turn with its own result, so the latest result decides.</summary>
    private void ReadResult(JsonElement root)
    {
        // A refused start also writes a result. Its ID belongs to no conversation, so the init event must come first.
        if (SessionId is not null)
        {
            SessionId = root.GetText("session_id") ?? SessionId;
        }

        Completed = root.GetText("subtype") == "success" && !root.IsTrue("is_error");
        if (Completed)
        {
            Error = null;
            _requestError = null;
            ReadAnswer(root);
        }
        else
        {
            Error = DescribeError(root);
        }

        ReadUsage(root);
    }

    private void ReadAnswer(JsonElement root)
    {
        if (GetStructuredAnswer(root) is { } structured)
        {
            Answer = structured;
            _hasStructuredAnswer = true;
        }
        else if (!_hasStructuredAnswer)
        {
            Answer = root.GetText("result") ?? Answer;
        }
    }

    private string DescribeError(JsonElement root)
    {
        long? httpStatus = root.GetInteger("api_error_status");
        string?[] parts =
        [
            root.GetText("subtype"),
            root.GetText("startup_failure_reason"),
            _requestError,
            httpStatus is null ? null : $"HTTP {httpStatus}",
            root.GetText("result"),
            root.GetChild("errors")?.ToString()
        ];
        return string.Join(' ', parts.Where(part => part is not null));
    }

    private void ReadUsage(JsonElement root)
    {
        // Follow-up results without their own turn carry zeroed usage.
        if (root.GetInteger("num_turns") == 0)
        {
            return;
        }

        if (root.GetChild("usage") is { } usage)
        {
            InputTokens = usage.GetInteger("input_tokens") + (usage.GetInteger("cache_creation_input_tokens") ?? 0);
            CachedInputTokens = usage.GetInteger("cache_read_input_tokens");
            OutputTokens = usage.GetInteger("output_tokens");
        }

        if (Model is { } model && root.GetChild("modelUsage") is { ValueKind: JsonValueKind.Object } models)
        {
            // Other entries belong to subagents and helper calls.
            ContextWindow = models.EnumerateObject()
                .Where(entry => ModelIdentity.IsSame(entry.Name, model) || ModelIdentity.IsSame(model, entry.Name))
                .Select(entry => entry.Value.GetInteger("contextWindow"))
                .FirstOrDefault(window => window is not null) ?? ContextWindow;
        }
    }
}
