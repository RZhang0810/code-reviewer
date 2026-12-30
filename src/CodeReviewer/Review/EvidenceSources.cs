using CodeReviewer.Checkout;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>Everything collected for one job before its evidence files are written.</summary>
internal sealed record EvidenceSources
{
    public required ProjectContext Project { get; init; }
    public required ReviewJob Job { get; init; }
    public required GitLabMergeRequest MergeRequest { get; init; }
    public required RevisionIdentity Revision { get; init; }
    public required ICheckoutLease Lease { get; init; }

    /// <summary>The complete merge request comparison.</summary>
    public required ChangeSet Full { get; init; }
    public required ScopeDecision Scope { get; init; }
    public required EvidenceDiffCheck DiffCheck { get; init; }

    /// <summary>Every finding of this reviewer on the merge request, in any status.</summary>
    public required IReadOnlyList<Finding> Findings { get; init; }
    public required IReadOnlyList<GitLabCommit> Commits { get; init; }
    public required IReadOnlyList<GitLabDiscussion> Discussions { get; init; }

    /// <summary>What this reviewer wrote to the merge request, used to recognize its own comments.</summary>
    public required IReadOnlyList<PublicationIntent> Publications { get; init; }
}
