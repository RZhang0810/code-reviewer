namespace CodeReviewer.Persistence;

/// <summary>
/// Review jobs and the one-active-job-per-merge-request slot. A partial unique index enforces the slot, so two
/// processes cannot both take it. Every change by a worker checks the lease owner and returns false when it was lost.
/// </summary>
public interface IJobStore
{
    /// <summary>
    /// Atomically creates a job in <see cref="JobState.Admitting"/>. Calling it again for the same note returns that
    /// note's newest job with <c>Acquired</c> true only while it is still admitting, which makes a replayed command safe.
    /// When another note's job is active, returns that job with <c>Acquired</c> false.
    /// </summary>
    Task<SlotResult> TryAcquireSlotAsync(NewReviewJob job, CancellationToken cancellationToken);

    /// <summary>
    /// Moves an admitting job to <see cref="JobState.Queued"/> and sets its deadline. For a fresh request, the same
    /// transaction records the note ID on the job and retires all active sessions of the merge request exactly once.
    /// </summary>
    Task ScheduleAsync(Guid jobId, DateTimeOffset deadline, CancellationToken cancellationToken);

    /// <summary>Records a real decline so a replay can send a missing reply without starting a review.</summary>
    Task DeclineAsync(Guid jobId, string reason, CancellationToken cancellationToken);

    /// <summary>Deletes an interrupted admission so the same command can retry. Leaves any later state intact.</summary>
    Task ReleaseAdmissionAsync(Guid jobId, CancellationToken cancellationToken);

    Task<ReviewJob?> GetAsync(Guid jobId, CancellationToken cancellationToken);

    Task<ReviewJob?> GetActiveAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);

    /// <summary>Newest first, any state.</summary>
    Task<IReadOnlyList<ReviewJob>> ListAsync(MergeRequestKey mergeRequest, int limit, CancellationToken cancellationToken);

    /// <summary>All admitting, queued and running jobs, oldest first.</summary>
    Task<IReadOnlyList<ReviewJob>> ListActiveAsync(CancellationToken cancellationToken);

    /// <summary>Extends a queued or running job's deadline at startup without changing its attempts or lease.</summary>
    Task ExtendDeadlineAsync(Guid jobId, DateTimeOffset deadline, CancellationToken cancellationToken);

    /// <summary>
    /// Leases the oldest queued job, or a running job whose lease expired, for a project in <paramref name="projects"/>.
    /// Moves it to Running, increments the attempt and keeps its stage so finished work is not repeated.
    /// </summary>
    Task<ReviewJob?> LeaseNextAsync(
        string owner,
        TimeSpan lease,
        IReadOnlyCollection<ProjectKey> projects,
        CancellationToken cancellationToken);

    /// <summary>Extends the lease. Returns the current job, or null when the lease was lost.</summary>
    Task<ReviewJob?> RenewAsync(Guid jobId, string owner, TimeSpan lease, CancellationToken cancellationToken);

    Task<bool> SetStageAsync(Guid jobId, string owner, JobStage stage, CancellationToken cancellationToken);

    Task<bool> SetPreparedAsync(
        Guid jobId,
        string owner,
        RevisionIdentity revision,
        ReviewScopeKind effectiveScope,
        string? scopeNote,
        string? incrementalFromSha,
        string promptVersion,
        CancellationToken cancellationToken);

    /// <summary>
    /// Returns the job's primary verifier. The first call picks the next agent in the rotation and stores both the
    /// choice and the advanced rotation in one transaction. Later calls return the stored choice.
    /// </summary>
    Task<string> AssignPrimaryVerifierAsync(
        Guid jobId,
        string owner,
        IReadOnlyList<string> rotation,
        CancellationToken cancellationToken);

    /// <summary>Ends a job in a terminal state and releases the slot.</summary>
    Task<bool> FinishAsync(Guid jobId, string owner, JobState state, string? detail, CancellationToken cancellationToken);

    /// <summary>Returns a running job to the queue. Requeueing preserves the attempt count and current deadline.</summary>
    Task<bool> RequeueAsync(Guid jobId, string owner, string reason, CancellationToken cancellationToken);

    /// <summary>
    /// Ends a displaced job as Superseded and creates one queued replacement for the same command in one transaction.
    /// The replacement keeps the fresh note ID but never retires sessions again. Returns null when the lease was lost.
    /// </summary>
    Task<ReviewJob?> SupersedeAsync(
        Guid jobId,
        string owner,
        string reason,
        DateTimeOffset replacementDeadline,
        CancellationToken cancellationToken);

    /// <summary>Asks the active job to stop. A job that is not running yet ends as Cancelled immediately.</summary>
    Task<ReviewJob?> RequestCancelAsync(MergeRequestKey mergeRequest, string reason, CancellationToken cancellationToken);

    /// <summary>Releases admitting jobs left by a stopped process, so their commands can be replayed. Returns how many.</summary>
    Task<int> ReleaseStaleAdmissionsAsync(DateTimeOffset olderThan, CancellationToken cancellationToken);

    Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken cancellationToken);
}
