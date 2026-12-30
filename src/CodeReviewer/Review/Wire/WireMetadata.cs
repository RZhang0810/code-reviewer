namespace CodeReviewer.Review.Wire;

internal sealed record WireMetadata
{
    public required bool? TitleAccurate { get; init; }
    public required bool? DescriptionAccurate { get; init; }
    public required string Evidence { get; init; }
    public required string? ProposedTitle { get; init; }
    public required string? ProposedDescription { get; init; }
}
