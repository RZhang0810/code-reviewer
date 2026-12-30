namespace CodeReviewer.Review.Wire;

internal sealed record WireRecheckResult
{
    public required string IssueId { get; init; }
    public required string Verdict { get; init; }
    public required string Evidence { get; init; }
    public required string? MaterialNewEvidence { get; init; }
}
