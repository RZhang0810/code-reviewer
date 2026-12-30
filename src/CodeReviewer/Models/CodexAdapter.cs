using System.Globalization;
using System.Text.Json;
using CodeReviewer.Processes;

namespace CodeReviewer.Models;

/// <summary>
/// Runs GPT models through <c>codex exec</c>. The launch directory is never trusted with <c>--trust</c>, so Codex
/// ignores project configuration, hooks and rules. It looks only at the launch directory because that is not a Git
/// repository.
/// </summary>
internal sealed class CodexAdapter : IAgentAdapter
{
    /// <summary>The CLI rejects longer input after the session was created.</summary>
    private const int MaxInputCharacters = 1 << 20;

    public AgentCli Cli => AgentCli.Codex;
    public string ToolName => "codex";
    public string AccessMode => "danger-full-access";
    public IReadOnlyList<string> SignInArguments { get; } = ["login", "status"];
    public IReadOnlyList<string> ModelListArguments { get; } = ["debug", "models"];

    public string? FindProfileProblem(string profileDirectory) => null;

    public AgentFailure? FindProblem(AgentInvocation invocation)
    {
        if (invocation.Prompt.Length > MaxInputCharacters)
        {
            return new AgentFailure(
                AgentTurnStatus.Failed,
                "The prompt is longer than the 1,048,576 characters that the Codex CLI accepts.");
        }

        using JsonDocument schema = JsonDocument.Parse(invocation.Schema);
        return StrictSchema.FindViolation(schema.RootElement) is { } violation
            ? new AgentFailure(AgentTurnStatus.Failed, $"The JSON Schema breaks OpenAI's strict rules: {violation}.")
            : null;
    }

    public IReadOnlyList<string> CreateArguments(AgentInvocation invocation)
    {
        // --no-daemon is a top-level option. It keeps the run out of a background server shared with other sessions.
        List<string> arguments =
        [
            "--no-daemon",
            "exec",
            "--json",
            "--skip-git-repo-check",
            "--dangerously-bypass-approvals-and-sandbox",
            "--output-schema", invocation.SchemaFile,
            "-o", invocation.LastMessageFile,
            "-m", invocation.Agent.Model,
            "--effort", invocation.Agent.Effort,

            // Local memories would carry conclusions between the reviewer and verifier sessions.
            "-c", "memories.use_memories=false",
            "-c", "memories.generate_memories=false"
        ];
        if (invocation.Agent.Settings.ContextWindow is { } window)
        {
            arguments.AddRange(CreateWindowArguments(window));
        }

        // The directory option must come before the resume command.
        arguments.AddRange(["-C", invocation.LaunchDirectory]);
        if (invocation.ResumeSessionId is { } sessionId)
        {
            arguments.AddRange(["resume", sessionId]);
        }

        arguments.Add("-");
        return arguments;
    }

    public string CreateInput(string prompt) => prompt;

    public IReadOnlyDictionary<string, string?> CreateEnvironment(string profileDirectory) =>
        AgentEnvironment.Create(("CODEX_HOME", profileDirectory));

    public AgentEventReader CreateReader() => new CodexEventReader();

    public bool IsSignedIn(ProcessResult result) => result.Succeeded;

    public IReadOnlyList<AgentModelInfo>? ReadModels(string output)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(output);
            return document.RootElement.GetChild("models") is { ValueKind: JsonValueKind.Array } models
                ? models.EnumerateArray().Select(ReadModel).OfType<AgentModelInfo>().ToList()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The CLI lowers a window above the model's maximum to that maximum. It never compacts later than at 90 percent,
    /// so that limit is set as well, in case the user's configuration has a lower one for a smaller window.
    /// </summary>
    private static string[] CreateWindowArguments(long window)
    {
        string size = window.ToString(CultureInfo.InvariantCulture);
        string compactAt = (window / 10 * 9).ToString(CultureInfo.InvariantCulture);
        return ["-c", $"model_context_window={size}", "-c", $"model_auto_compact_token_limit={compactAt}"];
    }

    private static AgentModelInfo? ReadModel(JsonElement model)
    {
        if (model.GetText("slug") is not { } id)
        {
            return null;
        }

        List<string>? efforts = model.GetChild("supported_reasoning_levels") is { ValueKind: JsonValueKind.Array } levels
            ? levels.EnumerateArray().Select(level => level.GetText("effort")).OfType<string>().ToList()
            : null;
        return new AgentModelInfo(id, efforts, model.GetInteger("max_context_window"));
    }
}
