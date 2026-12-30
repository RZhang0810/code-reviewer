using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>What every stage of one review run needs after preparation.</summary>
internal sealed record ReviewContext
{
    public required ProjectContext Project { get; init; }
    public required ReviewJob Job { get; init; }
    public required string LeaseOwner { get; init; }
    public required RevisionIdentity Revision { get; init; }

    /// <summary>The scope that is actually reviewed, which can be wider than requested.</summary>
    public required ReviewScopeKind Scope { get; init; }
    public required ReviewEvidence Evidence { get; init; }
    public required ICheckoutLease Checkout { get; init; }

    /// <summary>Redacted job failures shared by the verifiers for this revision. Never saved with the outcome.</summary>
    public IReadOnlyList<CiJobFailure> CiFailures { get; init; } = [];

    /// <summary>Latest time for model turns and diagnostics. It leaves time to publish before the job deadline.</summary>
    public required DateTimeOffset Deadline { get; init; }
    public required ModelTextCleaner Text { get; init; }
    public required ChangedPathIndex Paths { get; init; }

    public ReviewDepth Depth => Job.Request.Depth;
    public MergeRequestKey MergeRequest => Job.MergeRequest;
}
