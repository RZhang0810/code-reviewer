namespace CodeReviewer.Review;

/// <summary>The reviewed revision is no longer current.</summary>
/// <param name="message">Sanitized reason.</param>
/// <param name="mergeRequestOpen">False when the merge request was closed or merged, so no replacement is needed.</param>
public sealed class ReviewSupersededException(string message, bool mergeRequestOpen) : Exception(message)
{
    public bool MergeRequestOpen { get; } = mergeRequestOpen;
}
