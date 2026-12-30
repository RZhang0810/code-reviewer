namespace CodeReviewer.Domain;

/// <summary>A confirmed issue with an identity that stays stable across revisions of one merge request.</summary>
public sealed record Finding
{
    /// <summary>Stable ID such as <c>CR-1A2B3C4D</c>. Used in the hidden marker of the published discussion.</summary>
    public required string IssueId { get; init; }
    public required MergeRequestKey MergeRequest { get; init; }
    public required FindingPriority Priority { get; init; }
    public required bool Blocking { get; init; }

    /// <summary>The documented project policy that makes a P2 block. Null for every other case.</summary>
    public string? BlockingPolicyReason { get; init; }
    public required string Category { get; init; }
    public required CodeLocation Location { get; init; }
    public string? Symbol { get; init; }
    public required string Title { get; init; }

    /// <summary>Lowercase, whitespace-collapsed root cause used for matching.</summary>
    public required string NormalizedRootCause { get; init; }
    public required string RootCause { get; init; }
    public required string Scenario { get; init; }
    public required string Expected { get; init; }
    public required string Actual { get; init; }
    public required string Impact { get; init; }
    public required string Evidence { get; init; }
    public string? SuggestedFix { get; init; }

    /// <summary>Display names of the models whose evidence supports the issue.</summary>
    public required IReadOnlyList<string> Contributors { get; init; }

    /// <summary>Reasoning effort of the contributors by display name. Findings from older versions have none.</summary>
    public IReadOnlyDictionary<string, string> ContributorEfforts { get; init; } = new Dictionary<string, string>();
    public required string VerifiedBy { get; init; }
    public required FindingStatus Status { get; init; }

    /// <summary>Suppress repeated notifications in a resolved thread until the verdict changes.</summary>
    public RecheckVerdict? LastRecheckVerdict { get; init; }
    public required Guid FirstJobId { get; init; }
    public required Guid LastJobId { get; init; }

    /// <summary>Head commit of the diff where <see cref="Location"/> is valid. A recheck does not relocate the issue.</summary>
    public required string LastSeenHeadSha { get; init; }

    /// <summary>GitLab discussion that carries the issue, once published.</summary>
    public string? DiscussionId { get; init; }
    public long? NoteId { get; init; }
}
