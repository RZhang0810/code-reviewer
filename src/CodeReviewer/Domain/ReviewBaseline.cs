namespace CodeReviewer.Domain;

/// <summary>The last complete, published full review of a merge request.</summary>
public sealed record ReviewBaseline(
    MergeRequestKey MergeRequest,
    Guid JobId,
    RevisionIdentity Revision,
    ReviewDepth Depth,
    DateTimeOffset CompletedAt);
