namespace CodeReviewer.Domain;

/// <summary>Durable state of one review. Read-only snapshot; change it through <c>IJobStore</c>.</summary>
public sealed record ReviewJob
{
    public required Guid Id { get; init; }
    public required MergeRequestKey MergeRequest { get; init; }

    /// <summary>The note that requested the review. It survives replacement jobs.</summary>
    public required long NoteId { get; init; }
    public required string DiscussionId { get; init; }
    public required long RequesterId { get; init; }
    public required string RequesterUsername { get; init; }

    public required ReviewRequest Request { get; init; }
    public required JobState State { get; init; }
    public required JobStage Stage { get; init; }

    /// <summary>Set once preparation has captured the exact revision.</summary>
    public RevisionIdentity? Revision { get; init; }

    /// <summary>The scope actually reviewed, which can be wider than requested. Null until preparation decides.</summary>
    public ReviewScopeKind? EffectiveScope { get; init; }

    /// <summary>Why the effective scope differs from the requested one.</summary>
    public string? ScopeNote { get; init; }

    /// <summary>For an incremental review, the head commit of the baseline it starts from.</summary>
    public string? IncrementalFromSha { get; init; }

    public string? PromptVersion { get; init; }

    /// <summary>Agent key of the primary verifier. Assigned once per job and kept across retries and restarts.</summary>
    public string? PrimaryVerifier { get; init; }

    /// <summary>Note ID whose explicit fresh request retired the earlier sessions, if any.</summary>
    public long? FreshNoteId { get; init; }

    public Guid? ReplacesJobId { get; init; }

    /// <summary>0 for the original job, then 1, 2, ... for each replacement after a new commit.</summary>
    public int ReplacementOrdinal { get; init; }

    /// <summary>How many times a worker has started this job.</summary>
    public int Attempt { get; init; }
    public bool CancelRequested { get; init; }
    public required DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? StartedAt { get; init; }
    public DateTimeOffset? FinishedAt { get; init; }
    public DateTimeOffset? DeadlineAt { get; init; }
    public string? LeaseOwner { get; init; }
    public DateTimeOffset? LeaseExpiresAt { get; init; }

    /// <summary>Sanitized reason for a decline, failure, cancellation or supersession.</summary>
    public string? Detail { get; init; }

    public bool IsActive => State is JobState.Admitting or JobState.Queued or JobState.Running;
}
