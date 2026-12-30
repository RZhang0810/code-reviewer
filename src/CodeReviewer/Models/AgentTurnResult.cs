namespace CodeReviewer.Models;

public sealed record AgentTurnResult
{
    public required AgentTurnStatus Status { get; init; }

    /// <summary>The raw JSON object of the final answer when <see cref="Status"/> is Succeeded. Untrusted.</summary>
    public string? Json { get; init; }

    /// <summary>Sanitized local explanation of a failure. It never contains a session ID or path for GitLab.</summary>
    public string? Problem { get; init; }
    public required AgentSettingsReport Requested { get; init; }

    /// <summary>What the CLI confirmed. Null values are unconfirmed, not assumed.</summary>
    public AgentSettingsReport? Effective { get; init; }
    public TimeSpan Duration { get; init; }

    public bool Succeeded => Status == AgentTurnStatus.Succeeded;
}
