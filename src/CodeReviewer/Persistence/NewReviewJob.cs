namespace CodeReviewer.Persistence;

/// <summary>Data needed to take the review slot for one command.</summary>
public sealed record NewReviewJob(
    MergeRequestKey MergeRequest,
    long NoteId,
    string DiscussionId,
    long RequesterId,
    string RequesterUsername,
    ReviewRequest Request);
