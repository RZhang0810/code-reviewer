namespace CodeReviewer.Publication;

/// <summary>All evidence behind one recommendation.</summary>
public sealed record RecommendationInput
{
    public required MergeRequestSnapshot Snapshot { get; init; }

    /// <summary>Required when the project's settings or GitLab itself demand a successful pipeline.</summary>
    public required CiPolicy CiPolicy { get; init; }

    /// <summary>Saved outcomes, newest first.</summary>
    public required IReadOnlyList<ReviewOutcome> Outcomes { get; init; }

    /// <summary>Findings that count toward the recommendation, each once and with its latest status.</summary>
    public required IReadOnlyList<Finding> Findings { get; init; }

    /// <summary>A queued or running review, if any.</summary>
    public ReviewJob? ActiveJob { get; init; }

    /// <summary>The newest run when it failed, was cancelled or was superseded.</summary>
    public ReviewJob? LastUnsuccessfulJob { get; init; }
}
