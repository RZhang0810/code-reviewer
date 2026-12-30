using CodeReviewer.Review;
using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>
/// Lease checks read the clock inside the write transaction, so a wait for the database cannot hide an expired lease.
/// </summary>
internal sealed class JobStore(IDatabase database, TimeProvider time, ILogger<JobStore> logger) : IJobStore
{
    private const string VerifierRotation = "verifier_rotation";

    public Task<SlotResult> TryAcquireSlotAsync(NewReviewJob job, CancellationToken cancellationToken)
    {
        return database.WriteAsync(
            async (connection, _, token) =>
            {
                DateTimeOffset now = time.GetUtcNow();
                ReviewJob? earlier = await FindNewestForNoteAsync(connection, job, token);
                if (earlier is not null)
                {
                    return await ReplayAsync(connection, earlier, now, token);
                }

                ReviewJob? active = await FindActiveAsync(connection, job.MergeRequest, token);
                if (active is not null)
                {
                    return new SlotResult(false, active);
                }

                ReviewJob admitted = await ReviewJobRows.InsertAsync(connection, CreateAdmitting(job, now), token);
                return new SlotResult(true, admitted);
            },
            cancellationToken);
    }

    public Task ScheduleAsync(Guid jobId, DateTimeOffset deadline, CancellationToken cancellationToken)
    {
        return database.WriteAsync(
            async (connection, _, token) =>
            {
                DateTimeOffset now = time.GetUtcNow();
                ReviewJob job = await ReviewJobRows.FindAsync(connection, jobId, token)
                    ?? throw new InvalidOperationException(
                        $"Job {jobId:N} no longer holds the review slot. Process the command again.");
                if (job.State != JobState.Admitting)
                {
                    // Already queued, or cancelled in the meantime. Sessions must not be retired a second time.
                    logger.LogInformation("Job {JobId} is already {State} and was not scheduled again.", jobId, job.State);
                    return false;
                }

                long? freshNoteId = job.Request.Fresh ? job.NoteId : null;
                await connection.ExecuteAsync(
                    """
                    UPDATE review_jobs
                    SET state = 'Queued', deadline_at = $deadline, fresh_note_id = $freshNote
                    WHERE id = $id AND state = 'Admitting'
                    """,
                    command => command
                        .With("$id", jobId)
                        .With("$deadline", deadline)
                        .With("$freshNote", freshNoteId),
                    token);
                if (freshNoteId is long noteId)
                {
                    await RetireSessionsAsync(connection, job.MergeRequest, noteId, now, token);
                }

                return true;
            },
            cancellationToken);
    }

    public Task DeclineAsync(Guid jobId, string reason, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            UPDATE review_jobs
            SET state = 'Declined', finished_at = $now, detail = $reason
            WHERE id = $id AND state = 'Admitting'
            """,
            command => command
                .With("$id", jobId)
                .With("$now", time.GetUtcNow())
                .With("$reason", reason),
            cancellationToken);

    public Task ReleaseAdmissionAsync(Guid jobId, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            "DELETE FROM review_jobs WHERE id = $id AND state = 'Admitting'",
            command => command.With("$id", jobId),
            cancellationToken);

    public async Task<ReviewJob?> GetAsync(Guid jobId, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await ReviewJobRows.FindAsync(connection, jobId, cancellationToken);
    }

    public async Task<ReviewJob?> GetActiveAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await FindActiveAsync(connection, mergeRequest, cancellationToken);
    }

    public Task<IReadOnlyList<ReviewJob>> ListAsync(
        MergeRequestKey mergeRequest,
        int limit,
        CancellationToken cancellationToken) =>
        database.ListAsync(
            $"""
            SELECT *
            FROM review_jobs
            WHERE {ReviewJobRows.ForMergeRequest}
            ORDER BY sequence DESC
            LIMIT $limit
            """,
            command => command.With(mergeRequest).With("$limit", limit),
            ReviewJobRows.Mapper,
            cancellationToken);

    public Task<IReadOnlyList<ReviewJob>> ListActiveAsync(CancellationToken cancellationToken) =>
        database.ListAsync(
            $"SELECT * FROM review_jobs WHERE {ReviewJobRows.ActiveStates} ORDER BY sequence",
            static _ => { },
            ReviewJobRows.Mapper,
            cancellationToken);

    public Task ExtendDeadlineAsync(Guid jobId, DateTimeOffset deadline, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            UPDATE review_jobs
            SET deadline_at = MAX(COALESCE(deadline_at, 0), $deadline)
            WHERE id = $id AND state IN ('Queued', 'Running')
            """,
            command => command.With("$id", jobId).With("$deadline", deadline),
            cancellationToken);

    /// <summary>
    /// A job whose deadline passed, whose attempts are used up or whose cancellation was requested is returned as well.
    /// The worker has to finish it visibly. If it were skipped here, it would hold the review slot forever.
    /// </summary>
    public async Task<ReviewJob?> LeaseNextAsync(
        string owner,
        TimeSpan lease,
        IReadOnlyCollection<ProjectKey> projects,
        CancellationToken cancellationToken)
    {
        if (projects.Count == 0)
        {
            return null;
        }

        return await database.ExecuteReturningAsync(
            """
            UPDATE review_jobs
            SET state = 'Running',
                lease_owner = $owner,
                lease_expires_at = $expires,
                attempt = attempt + 1,
                started_at = COALESCE(started_at, $now)
            WHERE id =
            (
                SELECT job.id
                FROM review_jobs AS job
                WHERE (job.state = 'Queued' OR (job.state = 'Running' AND job.lease_expires_at <= $now))
                  AND EXISTS
                  (
                      SELECT 1
                      FROM json_each($projects) AS allowed
                      WHERE json_extract(allowed.value, '$.instanceKey') = job.instance_key
                        AND json_extract(allowed.value, '$.projectId') = job.project_id
                  )
                ORDER BY job.sequence
                LIMIT 1
            )
            RETURNING *
            """,
            command =>
            {
                DateTimeOffset now = time.GetUtcNow();
                command
                    .With("$owner", owner)
                    .With("$expires", now + lease)
                    .With("$now", now)
                    .With("$projects", StoredJson.Write(projects));
            },
            ReviewJobRows.Mapper,
            cancellationToken);
    }

    public Task<ReviewJob?> RenewAsync(
        Guid jobId,
        string owner,
        TimeSpan lease,
        CancellationToken cancellationToken)
    {
        return database.ExecuteReturningAsync(
            $"UPDATE review_jobs SET lease_expires_at = $expires WHERE {ReviewJobRows.OwnedJob} RETURNING *",
            command =>
            {
                DateTimeOffset now = time.GetUtcNow();
                command
                    .With("$id", jobId)
                    .With("$owner", owner)
                    .With("$now", now)
                    .With("$expires", now + lease);
            },
            ReviewJobRows.Mapper,
            cancellationToken);
    }

    public Task<bool> SetStageAsync(
        Guid jobId,
        string owner,
        JobStage stage,
        CancellationToken cancellationToken) =>
        UpdateOwnedAsync(jobId, owner, "stage = $stage", command => command.With("$stage", stage), cancellationToken);

    public Task<bool> SetPreparedAsync(
        Guid jobId,
        string owner,
        RevisionIdentity revision,
        ReviewScopeKind effectiveScope,
        string? scopeNote,
        string? incrementalFromSha,
        string promptVersion,
        CancellationToken cancellationToken) =>
        UpdateOwnedAsync(
            jobId,
            owner,
            """
            revision = $revision,
            effective_scope = $scope,
            scope_note = $scopeNote,
            incremental_from_sha = $fromSha,
            prompt_version = $promptVersion
            """,
            command => command
                .With("$revision", StoredJson.Write(revision))
                .With("$scope", effectiveScope)
                .With("$scopeNote", scopeNote)
                .With("$fromSha", incrementalFromSha)
                .With("$promptVersion", promptVersion),
            cancellationToken);

    /// <summary>
    /// The rotation is shared by all projects. A lost lease throws <see cref="LeaseLostException"/> and leaves the
    /// rotation unchanged.
    /// </summary>
    public Task<string> AssignPrimaryVerifierAsync(
        Guid jobId,
        string owner,
        IReadOnlyList<string> rotation,
        CancellationToken cancellationToken)
    {
        if (rotation.Count == 0)
        {
            throw new ArgumentException("At least one verifier is required.", nameof(rotation));
        }

        return database.WriteAsync(
            async (connection, _, token) =>
            {
                DateTimeOffset now = time.GetUtcNow();
                ReviewJob job = await ReviewJobRows.FindOwnedAsync(connection, jobId, owner, now, token)
                    ?? throw new LeaseLostException(jobId);
                if (job.PrimaryVerifier is string assigned)
                {
                    return assigned;
                }

                string verifier = rotation[(int)(await AdvanceRotationAsync(connection, token) % rotation.Count)];
                await connection.ExecuteAsync(
                    "UPDATE review_jobs SET primary_verifier = $verifier WHERE id = $id",
                    command => command.With("$id", jobId).With("$verifier", verifier),
                    token);
                return verifier;
            },
            cancellationToken);
    }

    /// <summary>
    /// A completed or partial job moves to the last stage. Any other job keeps its stage, which shows where it stopped.
    /// A cancelled job without its own detail keeps the reason given with the cancellation request.
    /// </summary>
    public Task<bool> FinishAsync(
        Guid jobId,
        string owner,
        JobState state,
        string? detail,
        CancellationToken cancellationToken)
    {
        if (state is JobState.Admitting or JobState.Queued or JobState.Running or JobState.Declined)
        {
            throw new ArgumentOutOfRangeException(nameof(state), state, "A running job must end in a terminal state.");
        }

        return UpdateOwnedAsync(
            jobId,
            owner,
            """
            state = $state,
            stage = CASE WHEN $state IN ('Completed', 'Partial') THEN 'Finished' ELSE stage END,
            finished_at = $now,
            lease_owner = NULL,
            lease_expires_at = NULL,
            detail = CASE WHEN $state = 'Cancelled' THEN COALESCE($detail, detail) ELSE $detail END
            """,
            command => command.With("$state", state).With("$detail", detail),
            cancellationToken);
    }

    /// <summary>A pending cancellation request survives, so the next worker ends the job as cancelled.</summary>
    public Task<bool> RequeueAsync(Guid jobId, string owner, string reason, CancellationToken cancellationToken) =>
        UpdateOwnedAsync(
            jobId,
            owner,
            """
            state = 'Queued',
            lease_owner = NULL,
            lease_expires_at = NULL,
            detail = CASE WHEN cancel_requested = 1 THEN detail ELSE $reason END
            """,
            command => command.With("$reason", reason),
            cancellationToken);

    /// <summary>
    /// A requested cancellation wins: the job then ends as Cancelled without a replacement and the result is null, as it
    /// is for a lost lease.
    /// </summary>
    public Task<ReviewJob?> SupersedeAsync(
        Guid jobId,
        string owner,
        string reason,
        DateTimeOffset replacementDeadline,
        CancellationToken cancellationToken)
    {
        return database.WriteAsync(
            async (connection, _, token) =>
            {
                DateTimeOffset now = time.GetUtcNow();
                ReviewJob? job = await ReviewJobRows.FindOwnedAsync(connection, jobId, owner, now, token);
                if (job is null)
                {
                    return null;
                }

                await connection.ExecuteAsync(
                    """
                    UPDATE review_jobs
                    SET state = $state, finished_at = $now, lease_owner = NULL, lease_expires_at = NULL, detail = $detail
                    WHERE id = $id
                    """,
                    command => command
                        .With("$id", jobId)
                        .With("$state", job.CancelRequested ? JobState.Cancelled : JobState.Superseded)
                        .With("$now", now)
                        .With("$detail", job.CancelRequested ? job.Detail ?? reason : reason),
                    token);
                return job.CancelRequested
                    ? null
                    : await ReviewJobRows.InsertAsync(
                        connection,
                        CreateReplacement(job, replacementDeadline, now),
                        token);
            },
            cancellationToken);
    }

    public Task<ReviewJob?> RequestCancelAsync(
        MergeRequestKey mergeRequest,
        string reason,
        CancellationToken cancellationToken) =>
        database.ExecuteReturningAsync(
            $"""
            UPDATE review_jobs
            SET cancel_requested = 1,
                detail = $reason,
                finished_at = CASE WHEN state = 'Running' THEN NULL ELSE $now END,
                state = CASE WHEN state = 'Running' THEN 'Running' ELSE 'Cancelled' END
            WHERE {ReviewJobRows.ForMergeRequest} AND {ReviewJobRows.ActiveStates}
            RETURNING *
            """,
            command => command
                .With(mergeRequest)
                .With("$reason", reason)
                .With("$now", time.GetUtcNow()),
            ReviewJobRows.Mapper,
            cancellationToken);

    /// <summary>
    /// Deletes the rows instead of ending them. A finished row would make a replayed command look handled, and it would
    /// keep the unique index entry of the note. Nothing refers to a job that was never scheduled.
    /// </summary>
    public Task<int> ReleaseStaleAdmissionsAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            "DELETE FROM review_jobs WHERE state = 'Admitting' AND admission_started_at < $limit",
            command => command.With("$limit", olderThan),
            cancellationToken);

    /// <summary>
    /// Deletes old finished jobs together with their results and usage records. For an open merge request it keeps the
    /// newest outcome of each scope, because the summary still shows them. Jobs behind a baseline or an unresolved
    /// finding always stay. Sessions, findings, baselines, command keys and publication intents are never deleted.
    /// </summary>
    public Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        database.WriteAsync(
            async (connection, _, token) =>
            {
                await connection.ExecuteAsync(
                    "DELETE FROM agent_turns WHERE job_id IS NULL AND started_at < $limit",
                    command => command.With("$limit", olderThan),
                    token);
                return await connection.ExecuteAsync(
                    """
                    DELETE FROM review_jobs
                    WHERE sequence IN
                    (
                        SELECT job.sequence
                        FROM review_jobs AS job
                        WHERE job.finished_at < $limit
                          AND NOT EXISTS
                          (
                              SELECT 1 FROM review_baselines AS baseline WHERE baseline.job_id = job.id
                          )
                          AND NOT EXISTS
                          (
                              SELECT 1
                              FROM findings AS finding
                              WHERE finding.instance_key = job.instance_key
                                AND finding.project_id = job.project_id
                                AND finding.merge_request_iid = job.merge_request_iid
                                AND finding.status IN ('Open', 'Uncertain')
                                AND job.id IN (finding.first_job_id, finding.last_job_id)
                          )
                          AND
                          (
                              EXISTS
                              (
                                  SELECT 1
                                  FROM tracked_merge_requests AS tracked
                                  WHERE tracked.instance_key = job.instance_key
                                    AND tracked.project_id = job.project_id
                                    AND tracked.merge_request_iid = job.merge_request_iid
                                    AND tracked.closed = 1
                              )
                              OR NOT EXISTS
                              (
                                  SELECT 1
                                  FROM review_outcomes AS own
                                  WHERE own.job_id = job.id
                                    AND NOT EXISTS
                                    (
                                        SELECT 1
                                        FROM review_outcomes AS newer
                                        JOIN review_jobs AS newer_job ON newer_job.id = newer.job_id
                                        WHERE newer.instance_key = own.instance_key
                                          AND newer.project_id = own.project_id
                                          AND newer.merge_request_iid = own.merge_request_iid
                                          AND newer.effective_scope = own.effective_scope
                                          AND newer_job.sequence > job.sequence
                                    )
                              )
                          )
                    )
                    """,
                    command => command.With("$limit", olderThan),
                    token);
            },
            cancellationToken);

    /// <summary>
    /// Handles a command that was processed before. An admission that never finished continues, and its age starts again
    /// so that it is not released as stale while it runs.
    /// </summary>
    private static async Task<SlotResult> ReplayAsync(
        SqliteConnection connection,
        ReviewJob earlier,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        int continued = await connection.ExecuteAsync(
            "UPDATE review_jobs SET admission_started_at = $now WHERE id = $id AND state = 'Admitting'",
            command => command.With("$id", earlier.Id).With("$now", now),
            cancellationToken);
        return new SlotResult(continued == 1, earlier);
    }

    private static Task<ReviewJob?> FindNewestForNoteAsync(
        SqliteConnection connection,
        NewReviewJob job,
        CancellationToken cancellationToken) =>
        connection.FindAsync(
            """
            SELECT *
            FROM review_jobs
            WHERE instance_key = $instance AND project_id = $project AND note_id = $note
            ORDER BY replacement_ordinal DESC
            LIMIT 1
            """,
            command => command.With(job.MergeRequest.Project).With("$note", job.NoteId),
            ReviewJobRows.Mapper,
            cancellationToken);

    private static Task<ReviewJob?> FindActiveAsync(
        SqliteConnection connection,
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken) =>
        connection.FindAsync(
            $"SELECT * FROM review_jobs WHERE {ReviewJobRows.ForMergeRequest} AND {ReviewJobRows.ActiveStates}",
            command => command.With(mergeRequest),
            ReviewJobRows.Mapper,
            cancellationToken);

    private static ReviewJob CreateAdmitting(NewReviewJob job, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        MergeRequest = job.MergeRequest,
        NoteId = job.NoteId,
        DiscussionId = job.DiscussionId,
        RequesterId = job.RequesterId,
        RequesterUsername = job.RequesterUsername,
        Request = job.Request,
        State = JobState.Admitting,
        Stage = JobStage.Pending,
        CreatedAt = now
    };

    private static ReviewJob CreateReplacement(ReviewJob displaced, DateTimeOffset deadline, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        MergeRequest = displaced.MergeRequest,
        NoteId = displaced.NoteId,
        DiscussionId = displaced.DiscussionId,
        RequesterId = displaced.RequesterId,
        RequesterUsername = displaced.RequesterUsername,
        Request = displaced.Request,
        State = JobState.Queued,
        Stage = JobStage.Pending,
        FreshNoteId = displaced.FreshNoteId,
        ReplacesJobId = displaced.Id,
        ReplacementOrdinal = displaced.ReplacementOrdinal + 1,
        CreatedAt = now,
        DeadlineAt = deadline
    };

    private static Task<int> RetireSessionsAsync(
        SqliteConnection connection,
        MergeRequestKey mergeRequest,
        long noteId,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(
            $"""
            UPDATE agent_sessions
            SET retired_at = $now, retired_by_note_id = $note
            WHERE {ReviewJobRows.ForMergeRequest} AND retired_at IS NULL
            """,
            command => command
                .With(mergeRequest)
                .With("$note", noteId)
                .With("$now", now),
            cancellationToken);

    /// <summary>Returns how many assignments were made before this one.</summary>
    private static async Task<long> AdvanceRotationAsync(
        SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        long? previous = await connection.FindNumberAsync(
            "SELECT value FROM app_state WHERE name = $name",
            command => command.With("$name", VerifierRotation),
            cancellationToken);
        await connection.ExecuteAsync(
            """
            INSERT INTO app_state (name, value)
            VALUES ($name, 1)
            ON CONFLICT (name) DO UPDATE SET value = value + 1
            """,
            command => command.With("$name", VerifierRotation),
            cancellationToken);
        return previous ?? 0;
    }

    private async Task<bool> UpdateOwnedAsync(
        Guid jobId,
        string owner,
        string assignments,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken)
    {
        int changed = await database.ExecuteAsync(
            $"UPDATE review_jobs SET {assignments} WHERE {ReviewJobRows.OwnedJob}",
            command => bind(command
                .With("$id", jobId)
                .With("$owner", owner)
                .With("$now", time.GetUtcNow())),
            cancellationToken);
        return changed == 1;
    }
}
