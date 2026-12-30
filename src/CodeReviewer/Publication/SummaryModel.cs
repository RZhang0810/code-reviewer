using CodeReviewer.Merging;

namespace CodeReviewer.Publication;

/// <summary>Everything the summary shows. The same model always renders to the same text.</summary>
internal sealed record SummaryModel
{
    public required GitLabLinks Links { get; init; }
    public required MergeRequestSnapshot Snapshot { get; init; }
    public required Recommendation Recommendation { get; init; }
    public required ApprovalDecision Approval { get; init; }
    public required string ApprovalStatus { get; init; }

    /// <summary>State of the automatic merge, or null when there is nothing to say.</summary>
    public MergeStatus? Merge { get; init; }

    /// <summary>The full review to show, or null when none has finished.</summary>
    public required ReviewOutcome? Full { get; init; }

    /// <summary>Other results newer than <see cref="Full"/>, newest first. Each has its own section.</summary>
    public required IReadOnlyList<ReviewOutcome> Later { get; init; }

    /// <summary>Every known finding by issue ID, with its latest status and GitLab IDs.</summary>
    public required IReadOnlyDictionary<string, Finding> Findings { get; init; }

    /// <summary>Earlier issue IDs shown separately because a person resolved their threads.</summary>
    public required IReadOnlySet<string> ResolvedEarlierIssueIds { get; init; }

    /// <summary>The newest outcome that assessed the title and description.</summary>
    public required ReviewOutcome? Metadata { get; init; }

    /// <summary>While set, the note shows only a short status with the earlier result folded.</summary>
    public required ReviewJob? ActiveJob { get; init; }
    public required int FinishedReviewers { get; init; }
    public required int Reviewers { get; init; }

    /// <summary>Whole minutes since the active job started, so the text changes at most once a minute.</summary>
    public required int ActiveMinutes { get; init; }
    public required ReviewJob? LastUnsuccessfulJob { get; init; }

    /// <summary>
    /// Adds the latest status and GitLab IDs while keeping the outcome's location and its matching commit together.
    /// A recheck can refer to a location from an earlier revision.
    /// </summary>
    public Finding WithLatestStatus(Finding finding) => Findings.TryGetValue(finding.IssueId, out Finding? latest)
        ? finding with { Status = latest.Status, DiscussionId = latest.DiscussionId, NoteId = latest.NoteId }
        : finding;
}
