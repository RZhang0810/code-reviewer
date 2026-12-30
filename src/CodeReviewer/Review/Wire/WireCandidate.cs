namespace CodeReviewer.Review.Wire;

internal sealed record WireCandidate
{
    public required string LocalId { get; init; }
    public required string Priority { get; init; }
    public required string Category { get; init; }
    public required string Path { get; init; }
    public required string Side { get; init; }
    public required int? StartLine { get; init; }
    public required int? EndLine { get; init; }
    public required string? Symbol { get; init; }
    public required string Title { get; init; }
    public required string RootCause { get; init; }
    public required string Trigger { get; init; }
    public required string ExpectedBehavior { get; init; }
    public required string ActualBehavior { get; init; }
    public required string Impact { get; init; }
    public required string Evidence { get; init; }
    public required string? SuggestedFix { get; init; }
    public required double Confidence { get; init; }
    public required bool IntroducedByMergeRequest { get; init; }
}
