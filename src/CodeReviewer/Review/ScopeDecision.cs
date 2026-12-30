using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>What a job really reviews and why.</summary>
internal sealed record ScopeDecision
{
    public required ReviewScopeKind Kind { get; init; }

    /// <summary>Short, publishable explanation without local paths. Callers escape it.</summary>
    public string? Note { get; init; }

    /// <summary>Head commit of the baseline of an incremental review.</summary>
    public string? IncrementalFromSha { get; init; }

    /// <summary>The comparison to review: the full one, or the change since the baseline.</summary>
    public required ChangeSet Changes { get; init; }

    /// <summary>Eligible files in scope.</summary>
    public required IReadOnlyList<ChangedFile> Files { get; init; }

    /// <summary>Files in scope that are left out on purpose.</summary>
    public required IReadOnlyList<SkippedFile> Excluded { get; init; }

    /// <summary>How the requested focus was resolved. Set only for focused reviews.</summary>
    public FocusMatch? Focus { get; init; }

    /// <summary>Findings to evaluate again, independently of the files in scope for new findings.</summary>
    public IReadOnlyList<Finding> Rechecked { get; init; } = [];
}
