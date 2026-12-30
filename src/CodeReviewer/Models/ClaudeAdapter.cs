using System.Globalization;
using System.Text;
using System.Text.Json;
using CodeReviewer.Processes;

namespace CodeReviewer.Models;

/// <summary>
/// Runs Claude models through <c>claude</c> with the same account selection as the user's PowerShell wrapper.
/// <c>--setting-sources user</c> and <c>--strict-mcp-config</c> keep settings, hooks, skills and MCP servers of the
/// checkout from loading, which print mode would otherwise do without asking.
/// </summary>
internal sealed class ClaudeAdapter : IAgentAdapter
{
    private const long LongContextWindow = 1_000_000;
    private const int MaxInputBytes = 10_000_000;

    /// <summary>Windows allows 32,767 characters. The rest is left for the executable path.</summary>
    private const int MaxArgumentCharacters = 32_000;

    public AgentCli Cli => AgentCli.Claude;
    public string ToolName => "claude";
    public string AccessMode => "bypassPermissions";
    public IReadOnlyList<string> SignInArguments { get; } = ["auth", "status", "--json"];
    public IReadOnlyList<string>? ModelListArguments => null;

    public string? FindProfileProblem(string profileDirectory) => null;

    public AgentFailure? FindProblem(AgentInvocation invocation)
    {
        if (Encoding.UTF8.GetByteCount(invocation.Prompt) > MaxInputBytes)
        {
            return new AgentFailure(AgentTurnStatus.Failed, "The prompt is larger than the 10 MB that the Claude CLI accepts.");
        }

        return CountCharacters(CreateArguments(invocation)) > MaxArgumentCharacters
            ? new AgentFailure(AgentTurnStatus.Failed, "The JSON Schema is too long for a Windows command line.")
            : null;
    }

    public IReadOnlyList<string> CreateArguments(AgentInvocation invocation)
    {
        // The CLI caps the auto-compact window at the model's own maximum, so 1M is right for every model. Without the
        // option it compacts current models near 400K tokens. The schema has no file option.
        long window = invocation.Agent.Settings.ContextWindow ?? LongContextWindow;
        List<string> arguments =
        [
            "-p",
            "--output-format", "stream-json",
            "--verbose",
            "--json-schema", invocation.Schema,
            "--model", invocation.Agent.Model,
            "--effort", invocation.Agent.Effort,
            "--autocompact", window == LongContextWindow ? "1M" : window.ToString(CultureInfo.InvariantCulture),
            "--dangerously-skip-permissions",
            "--setting-sources", "user",
            "--strict-mcp-config"
        ];
        if (invocation.ResumeSessionId is { } sessionId)
        {
            arguments.AddRange(["--resume", sessionId]);
        }

        return arguments;
    }

    public string CreateInput(string prompt) => prompt;

    public IReadOnlyDictionary<string, string?> CreateEnvironment(string profileDirectory) => AgentEnvironment.Create(
        ("CLAUDE_CONFIG_DIR", profileDirectory),

        // The wrapper sets 0 together with --dangerously-skip-permissions.
        ("CLAUDE_CODE_SUBPROCESS_ENV_SCRUB", "0"),

        // Wait for subagents before producing the turn's final result.
        ("CLAUDE_CODE_DISABLE_BACKGROUND_TASKS", "1"),

        // Reviewer and verifier sessions share a directory. Auto memory would carry conclusions between them and
        // past a fresh request.
        ("CLAUDE_CODE_DISABLE_AUTO_MEMORY", "1"),

        // Merge request text in the prompt must not attach local files or change the effort.
        ("CLAUDE_CODE_DISABLE_FILE_MENTIONS", "1"),
        ("CLAUDE_CODE_DISABLE_ULTRATHINK", "1"),

        // A turn fails instead of continuing on another model.
        ("CLAUDE_CODE_DISABLE_MODEL_ACCESS_FALLBACK", "1"),
        ("CLAUDE_CODE_DISABLE_REFUSAL_FALLBACK", "1"),
        ("CLAUDE_CODE_STARTUP_FAILURE_RESULTS", "1"));

    public AgentEventReader CreateReader() => new ClaudeEventReader();

    /// <summary>The output also names the account and organization, so only the state is read.</summary>
    public bool IsSignedIn(ProcessResult result)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(result.StandardOutput);
            return document.RootElement.IsTrue("loggedIn");
        }
        catch (JsonException)
        {
            return false;
        }
    }

    public IReadOnlyList<AgentModelInfo>? ReadModels(string output) => null;

    /// <summary>Upper bound of the command line: each argument gets quotes and a space, and quotes and backslashes can double.</summary>
    private static int CountCharacters(IReadOnlyList<string> arguments) =>
        arguments.Sum(argument => argument.Length + argument.Count(character => character is '"' or '\\') + 3);
}
