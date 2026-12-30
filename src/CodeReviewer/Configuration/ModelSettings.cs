using CodeReviewer.Models;

namespace CodeReviewer.Configuration;

public sealed class ModelSettings
{
    /// <summary>Agents by stable key. The key is part of the session identity, so keep it unchanged.</summary>
    public Dictionary<string, AgentSettings> Agents { get; set; } = CreateDefaultAgents();

    /// <summary>Tried in order.</summary>
    public List<AgentAssignment> Dispatchers { get; set; } =
    [
        new() { Agent = "haiku", GeneralEffort = "xhigh", InDepthEffort = "xhigh" },
        new() { Agent = "terra", GeneralEffort = "xhigh", InDepthEffort = "xhigh" }
    ];

    /// <summary>All of them run for every review.</summary>
    public List<AgentAssignment> Reviewers { get; set; } =
    [
        new() { Agent = "gemini", GeneralEffort = "high", InDepthEffort = "xhigh" },
        new() { Agent = "opus", GeneralEffort = "high", InDepthEffort = "xhigh" },
        new() { Agent = "astra", GeneralEffort = "xhigh", InDepthEffort = "max" }
    ];

    /// <summary>The primary verifier alternates between these. The next one in the list is the alternate.</summary>
    public List<AgentAssignment> Verifiers { get; set; } =
    [
        new() { Agent = "astra", GeneralEffort = "max", InDepthEffort = "max" },
        new() { Agent = "opus", GeneralEffort = "xhigh", InDepthEffort = "xhigh" }
    ];

    /// <summary>Tried in order for the final check before a merge. They see no code.</summary>
    public List<AgentAssignment> FinalCheckers { get; set; } =
    [
        new() { Agent = "opus", GeneralEffort = "high", InDepthEffort = "high" },
        new() { Agent = "astra", GeneralEffort = "high", InDepthEffort = "high" }
    ];

    private static Dictionary<string, AgentSettings> CreateDefaultAgents() => new()
    {
        ["haiku"] = new()
        {
            Cli = AgentCli.Claude,
            DisplayName = "Claude Haiku 5.5",
            Model = "claude-haiku-5-5",
            ContextWindow = 1_000_000,
            ProfileDirectory = @"%USERPROFILE%\.claude-personal"
        },
        ["terra"] = new()
        {
            Cli = AgentCli.Codex,
            DisplayName = "GPT-6.1 Terra",
            Model = "gpt-6.1-terra",
            ContextWindow = 1_000_000,
            ProfileDirectory = @"%USERPROFILE%\.codex"
        },
        ["gemini"] = new()
        {
            Cli = AgentCli.Agy,
            DisplayName = "Gemini Neon",
            Model = "gemini-4-neon",
            ModelTemplate = "{model}-{effort}",
            ProfileDirectory = @"%USERPROFILE%\.gemini\antigravity-cli"
        },
        ["opus"] = new()
        {
            Cli = AgentCli.Claude,
            DisplayName = "Claude Opus 5.6",
            Model = "claude-opus-5-6",
            ContextWindow = 1_000_000,
            ProfileDirectory = @"%USERPROFILE%\.claude-personal"
        },
        ["astra"] = new()
        {
            Cli = AgentCli.Codex,
            DisplayName = "GPT-6.3 Astra",
            Model = "gpt-6.3-astra",
            ContextWindow = 1_000_000,
            ProfileDirectory = @"%USERPROFILE%\.codex"
        }
    };
}
