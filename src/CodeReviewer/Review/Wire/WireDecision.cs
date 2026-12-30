namespace CodeReviewer.Review.Wire;

internal sealed record WireDecision
{
    public required string CandidateId { get; init; }
    public required string Disposition { get; init; }
    public required string Priority { get; init; }
    public required string Reason { get; init; }
    public required string? DuplicateOf { get; init; }
    public required string? Scenario { get; init; }
    public required bool IntroducedOrWorsened { get; init; }
    public required bool FixAddressesCause { get; init; }
    public required string? VerifiedFix { get; init; }

    /// <summary>An earlier issue with the same root cause.</summary>
    public required string? PriorIssueId { get; init; }

    /// <summary>The only way to raise an issue again that a person dismissed.</summary>
    public required string? MaterialNewEvidence { get; init; }
}
