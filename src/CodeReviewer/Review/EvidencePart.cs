namespace CodeReviewer.Review;

/// <summary>One part of a longer evidence text.</summary>
/// <param name="Lines">Content without line ends.</param>
/// <param name="Continues">What the first line continues, or null when the part starts at a natural boundary.</param>
internal sealed record EvidencePart(IReadOnlyList<string> Lines, string? Continues);
