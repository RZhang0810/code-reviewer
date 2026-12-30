namespace CodeReviewer.Domain;

/// <summary>
/// One issue proposed by a reviewer after validation. <see cref="CandidateId"/> is anonymous: it never reveals
/// the reviewer, so it is safe to show to the verifier. The contributing agent is stored separately.
/// </summary>
public sealed record CandidateFinding
{
    public required string CandidateId { get; init; }
    public required FindingPriority Priority { get; init; }
    public required string Category { get; init; }
    public required CodeLocation Location { get; init; }
    public string? Symbol { get; init; }
    public required string Title { get; init; }
    public required string RootCause { get; init; }
    public required string Trigger { get; init; }
    public required string Expected { get; init; }
    public required string Actual { get; init; }
    public required string Impact { get; init; }
    public required string Evidence { get; init; }
    public string? SuggestedFix { get; init; }

    /// <summary>Reviewer confidence from 0 to 1.</summary>
    public double Confidence { get; init; }
    public bool IntroducedByMergeRequest { get; init; }
}
