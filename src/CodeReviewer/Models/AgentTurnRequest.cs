namespace CodeReviewer.Models;

/// <summary>One turn in the persistent conversation of an agent and role on a merge request.</summary>
public sealed record AgentTurnRequest
{
    public required MergeRequestKey MergeRequest { get; init; }

    /// <summary>Null for work outside a review job, such as dispatching or answering a question.</summary>
    public Guid? JobId { get; init; }

    /// <summary>Key in <see cref="ModelSettings.Agents"/>.</summary>
    public required string AgentKey { get; init; }
    public required AgentRole Role { get; init; }

    /// <summary>Starts an empty conversation and never continues it. Earlier sessions of the agent stay untouched.</summary>
    public bool NewSession { get; init; }

    /// <summary>True when a second verifier judges critical cases independently. Only the console shows this.</summary>
    public bool IsSecondOpinion { get; init; }

    /// <summary>Requested effort name, for example <c>xhigh</c>.</summary>
    public required string Effort { get; init; }

    /// <summary>The full prompt. It goes to standard input, never to a command line.</summary>
    public required string Prompt { get; init; }

    /// <summary>JSON Schema the final answer must follow.</summary>
    public required string JsonSchema { get; init; }

    /// <summary>Limit for the model process itself. Waiting for a busy session or a free process slot does not count.</summary>
    public required TimeSpan Timeout { get; init; }

    /// <summary>Latest time at which the turn may still start or run. Usually the job deadline.</summary>
    public required DateTimeOffset Deadline { get; init; }
}
