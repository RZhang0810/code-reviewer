namespace CodeReviewer.Review.Wire;

/// <summary>A rejected candidate that the reviewer no longer supports.</summary>
internal sealed record WireWithdrawal
{
    public required string LocalId { get; init; }
    public required string Reason { get; init; }
}
