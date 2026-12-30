namespace CodeReviewer.Review.Wire;

internal sealed record WireSkippedFile
{
    public required string Path { get; init; }
    public required string Kind { get; init; }
    public required string Reason { get; init; }
}
