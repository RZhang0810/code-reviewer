using System.Text.Json;
using CodeReviewer.Processes;

namespace CodeReviewer.Models;

/// <summary>
/// Runs Gemini models through <c>agy</c>. It loads customizations only from the folder it starts in and from that
/// folder's parents up to a repository root, so the checkout in the <c>source</c> subfolder stays inert. For the same
/// reason <c>--add-dir</c> must never name the checkout: an added folder counts as a workspace.
/// </summary>
internal sealed class AgyAdapter : IAgentAdapter
{
    private const string DefaultProfile = @"%USERPROFILE%\.gemini\antigravity-cli";

    public AgentCli Cli => AgentCli.Agy;
    public string ToolName => "agy";
    public string AccessMode => "always-proceed";
    public IReadOnlyList<string> SignInArguments { get; } = ["--no-server", "login", "--status"];
    public IReadOnlyList<string> ModelListArguments { get; } = ["--no-server", "models"];

    public string? FindProfileProblem(string profileDirectory)
    {
        string usual = ResolvedAgent.ExpandDirectory(DefaultProfile);
        return usual.Equals(profileDirectory, StringComparison.OrdinalIgnoreCase)
            ? null
            : "agy always uses its default profile directory, so a different one cannot be configured.";
    }

    public AgentFailure? FindProblem(AgentInvocation invocation) => null;

    public IReadOnlyList<string> CreateArguments(AgentInvocation invocation)
    {
        // --no-server keeps the run out of a shared server that belongs to other sessions. No option sets the context
        // window: agy always uses the model's own maximum.
        List<string> arguments =
        [
            "--no-server",
            "--input-format", "stream-json",
            "--output-format", "stream-json",
            "--json-schema", invocation.SchemaFile,
            "--model", invocation.Agent.Model,
            "--effort", invocation.Agent.Effort,
            "--dangerously-skip-permissions",
            "--disable-slash-commands"
        ];
        if (invocation.ResumeSessionId is { } sessionId)
        {
            arguments.AddRange(["--conversation", sessionId]);
        }

        return arguments;
    }

    public string CreateInput(string prompt)
    {
        var message = new { Event = "user", Message = new { Content = prompt } };
        return JsonSerializer.Serialize(message, JsonDefaults.Compact) + "\n";
    }

    public IReadOnlyDictionary<string, string?> CreateEnvironment(string profileDirectory) => AgentEnvironment.Create();

    public AgentEventReader CreateReader() => new AgyEventReader();

    public bool IsSignedIn(ProcessResult result) => result.Succeeded;

    /// <summary>Each line holds a model slug, whitespace and a display name.</summary>
    public IReadOnlyList<AgentModelInfo>? ReadModels(string output)
    {
        List<AgentModelInfo> models = output
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(line => line.Split((char[]?)null, 2, StringSplitOptions.RemoveEmptyEntries)[0])
            .Select(slug => new AgentModelInfo(slug, null, null))
            .ToList();
        return models.Count == 0 ? null : models;
    }
}
