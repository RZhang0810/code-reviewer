using CodeReviewer.Models;

namespace CodeReviewer.Configuration;

/// <summary>One model reached through one local CLI.</summary>
public sealed class AgentSettings
{
    public AgentCli Cli { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;

    /// <summary>Turns a requested effort into the CLI's model name, for example <c>{model}-{effort}</c>. Null passes the model unchanged.</summary>
    public string? ModelTemplate { get; set; }

    /// <summary>Requested effort name to the value passed on the command line. Missing entries pass through.</summary>
    public Dictionary<string, string> EffortMap { get; set; } = [];

    /// <summary>
    /// Requested context window in tokens. With null, Claude requests 1M and Codex uses the profile or model default,
    /// which can be below the maximum. The agy CLI has no window option.
    /// </summary>
    public long? ContextWindow { get; set; }

    /// <summary>CLI profile root. Environment variables are expanded.</summary>
    public string ProfileDirectory { get; set; } = string.Empty;
}
