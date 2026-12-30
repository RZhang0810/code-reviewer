namespace CodeReviewer.Domain;

/// <summary>What one reviewer finished, used for coverage and for the summary.</summary>
public sealed record ReviewerOutcome
{
    public required string AgentKey { get; init; }
    public required string DisplayName { get; init; }

    /// <summary>True only for a valid, complete assessment with no unprocessed batches.</summary>
    public required bool Completed { get; init; }

    /// <summary>Sanitized reason when <see cref="Completed"/> is false.</summary>
    public string? FailureReason { get; init; }
    public required IReadOnlyList<string> InspectedFiles { get; init; }
    public required IReadOnlyList<SkippedFile> SkippedFiles { get; init; }
    public required IReadOnlyList<string> Limitations { get; init; }
    public int CandidateCount { get; init; }
    public bool TruncatedFindings { get; init; }
    public AgentSettingsReport? Requested { get; init; }
    public AgentSettingsReport? Effective { get; init; }
    public TimeSpan Duration { get; init; }
}
