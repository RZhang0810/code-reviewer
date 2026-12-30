using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>Prepared input for the reviewers and the verifier. Every file is redacted and private to this account.</summary>
public sealed record ReviewEvidence
{
    /// <summary>The job's evidence directory.</summary>
    public required string Directory { get; init; }

    /// <summary>What must be reviewed: the full comparison, or the change since the baseline.</summary>
    public required ChangeSet Scope { get; init; }

    /// <summary>The complete merge request comparison. It equals <see cref="Scope"/> unless the review is incremental.</summary>
    public required ChangeSet Full { get; init; }

    /// <summary>Files that must be covered. For a focused review this is what was recorded as in scope.</summary>
    public required IReadOnlyList<string> EligiblePaths { get; init; }
    public required IReadOnlyList<SkippedFile> Excluded { get; init; }

    /// <summary>Unexpected gaps that make coverage partial.</summary>
    public required IReadOnlyList<string> Gaps { get; init; }

    /// <summary>Evidence files with a short description, listed in the prompt. Paths are absolute.</summary>
    public required IReadOnlyList<EvidenceFile> Files { get; init; }

    /// <summary>Earlier findings of this reviewer on the merge request.</summary>
    public required IReadOnlyList<Finding> PriorFindings { get; init; }

    /// <summary>Earlier findings selected for this job's recheck pass.</summary>
    public IReadOnlyList<Finding> RecheckTargets { get; init; } = [];
}
