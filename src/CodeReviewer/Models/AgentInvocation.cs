namespace CodeReviewer.Models;

/// <summary>Everything an adapter needs to start one turn.</summary>
internal sealed record AgentInvocation
{
    public required ResolvedAgent Agent { get; init; }
    public required string LaunchDirectory { get; init; }
    public required string Prompt { get; init; }

    /// <summary>The JSON Schema without insignificant whitespace.</summary>
    public required string Schema { get; init; }

    /// <summary>File in the private turn directory that holds <see cref="Schema"/>.</summary>
    public required string SchemaFile { get; init; }

    /// <summary>File in the private turn directory for a CLI that can write its final answer there.</summary>
    public required string LastMessageFile { get; init; }

    /// <summary>Exact native session to continue, or null to create one.</summary>
    public string? ResumeSessionId { get; init; }
}
