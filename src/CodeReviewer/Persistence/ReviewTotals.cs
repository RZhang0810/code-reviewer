namespace CodeReviewer.Persistence;

/// <summary>What was finished since a point in time.</summary>
/// <param name="Reviews">Reviews with a published result.</param>
internal sealed record ReviewTotals(int Reviews, int Findings, int Failed)
{
    public static ReviewTotals None { get; } = new(0, 0, 0);
}
