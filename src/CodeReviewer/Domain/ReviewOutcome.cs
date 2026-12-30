namespace CodeReviewer.Domain;

/// <summary>
/// Everything a finished review established. Stored as JSON and used as the only input for rendering review results,
/// so the summary can be refreshed later without running a model.
/// </summary>
public sealed record ReviewOutcome
{
    public required Guid JobId { get; init; }
    public required MergeRequestKey MergeRequest { get; init; }
    public required RevisionIdentity Revision { get; init; }
    public required ReviewDepth Depth { get; init; }
    public required ReviewScope RequestedScope { get; init; }
    public required ReviewScopeKind EffectiveScope { get; init; }
    public string? ScopeNote { get; init; }

    /// <summary>Completed or Partial. Failed, cancelled and superseded jobs have no outcome.</summary>
    public required JobState State { get; init; }

    /// <summary>Every reason the review is partial. Empty for a complete review.</summary>
    public required IReadOnlyList<string> IncompleteReasons { get; init; }
    public required IReadOnlyList<ReviewerOutcome> Reviewers { get; init; }
    public required VerificationOutcome Verification { get; init; }
    public required ReviewCoverage Coverage { get; init; }

    /// <summary>Confirmed issues, including ones first reported by an earlier review and confirmed again.</summary>
    public required IReadOnlyList<Finding> Findings { get; init; }

    /// <summary>Results for earlier issues, including those checked during an ordinary review.</summary>
    public IReadOnlyList<RecheckResult> Rechecks { get; init; } = [];
    public IReadOnlyList<VerificationOutcome> RecheckVerifications { get; init; } = [];

    /// <summary>Absent on historical advisory reviews, which must never trigger an approval on upgrade.</summary>
    public bool AutoApprovalEnabled { get; init; }

    /// <summary>Absent on reviews from before automatic merging, which must never lead to a merge on upgrade.</summary>
    public bool AutoMergeEnabled { get; init; }
    public required MetadataAssessment Metadata { get; init; }

    /// <summary>Questions that verification could not settle. An uncertain potential blocker prevents Ready.</summary>
    public required IReadOnlyList<UncertainItem> Uncertainties { get; init; }
    public required DiagnosticsReport Diagnostics { get; init; }
    public required DateTimeOffset StartedAt { get; init; }
    public required DateTimeOffset FinishedAt { get; init; }
    public bool PublicationCompleted { get; init; }
}
