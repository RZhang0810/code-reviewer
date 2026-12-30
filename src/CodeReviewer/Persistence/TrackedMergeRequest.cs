namespace CodeReviewer.Persistence;

/// <summary>A merge request this reviewer has worked on.</summary>
/// <param name="Closed">True after GitLab confirmed that it was closed or merged.</param>
/// <param name="CheckoutPresent">True while the pinned checkout exists on disk.</param>
/// <param name="CheckoutProblem">Why the checkout could not be refreshed or removed, for example local edits.</param>
/// <param name="LastSnapshot">Last GitLab facts used for the summary.</param>
/// <param name="GitLabUpdatedAt">The merge request's own update time when it was last read.</param>
public sealed record TrackedMergeRequest(
    MergeRequestKey Key,
    bool Closed,
    bool CheckoutPresent,
    string? CheckoutProblem,
    MergeRequestSnapshot? LastSnapshot,
    DateTimeOffset? GitLabUpdatedAt,
    DateTimeOffset CreatedAt);
