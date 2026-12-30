using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>Reads and inserts review job rows on an open connection.</summary>
internal static class ReviewJobRows
{
    /// <summary>
    /// The condition for every change by a worker. An expired lease counts as lost even if nobody took the job yet.
    /// Needs <c>$id</c>, <c>$owner</c> and <c>$now</c>.
    /// </summary>
    public const string OwnedJob =
        "id = $id AND state = 'Running' AND lease_owner = $owner AND lease_expires_at > $now";

    /// <summary>States that hold the slot. The text matches the partial unique index.</summary>
    public const string ActiveStates = "state IN ('Admitting', 'Queued', 'Running')";

    public const string ForMergeRequest =
        "instance_key = $instance AND project_id = $project AND merge_request_iid = $iid";

    public static RowMapper<ReviewJob> Mapper { get; } = new("review_jobs", ["id"], Map);

    public static Task<ReviewJob?> FindAsync(
        SqliteConnection connection,
        Guid jobId,
        CancellationToken cancellationToken) =>
        connection.FindAsync(
            "SELECT * FROM review_jobs WHERE id = $id",
            command => command.With("$id", jobId),
            Mapper,
            cancellationToken);

    public static Task<ReviewJob?> FindOwnedAsync(
        SqliteConnection connection,
        Guid jobId,
        string owner,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        connection.FindAsync(
            $"SELECT * FROM review_jobs WHERE {OwnedJob}",
            command => command
                .With("$id", jobId)
                .With("$owner", owner)
                .With("$now", now),
            Mapper,
            cancellationToken);

    /// <summary>Inserts a job that no worker has started and returns the stored row.</summary>
    public static async Task<ReviewJob> InsertAsync(
        SqliteConnection connection,
        ReviewJob job,
        CancellationToken cancellationToken)
    {
        ReviewJob? stored = await connection.FindAsync(
            """
            INSERT INTO review_jobs (
                id, instance_key, project_id, merge_request_iid, note_id, discussion_id, requester_id,
                requester_username, request, state, stage, fresh_note_id, replaces_job_id, replacement_ordinal,
                created_at, admission_started_at, deadline_at)
            VALUES (
                $id, $instance, $project, $iid, $note, $discussion, $requester,
                $username, $request, $state, $stage, $freshNote, $replaces, $ordinal,
                $created, $created, $deadline)
            RETURNING *
            """,
            command => command
                .With("$id", job.Id)
                .With(job.MergeRequest)
                .With("$note", job.NoteId)
                .With("$discussion", job.DiscussionId)
                .With("$requester", job.RequesterId)
                .With("$username", job.RequesterUsername)
                .With("$request", StoredJson.Write(job.Request))
                .With("$state", job.State)
                .With("$stage", job.Stage)
                .With("$freshNote", job.FreshNoteId)
                .With("$replaces", job.ReplacesJobId)
                .With("$ordinal", job.ReplacementOrdinal)
                .With("$created", job.CreatedAt)
                .With("$deadline", job.DeadlineAt),
            Mapper,
            cancellationToken);
        return stored ?? throw new InvalidOperationException($"Job {job.Id:N} was not stored.");
    }

    private static ReviewJob Map(SqliteDataReader reader) => new()
    {
        Id = reader.Id("id"),
        MergeRequest = reader.MergeRequest(),
        NoteId = reader.Number("note_id"),
        DiscussionId = reader.Text("discussion_id"),
        RequesterId = reader.Number("requester_id"),
        RequesterUsername = reader.Text("requester_username"),
        Request = reader.Json<ReviewRequest>("request"),
        State = reader.Name<JobState>("state"),
        Stage = reader.Name<JobStage>("stage"),
        Revision = reader.OptionalJson<RevisionIdentity>("revision"),
        EffectiveScope = reader.OptionalName<ReviewScopeKind>("effective_scope"),
        ScopeNote = reader.OptionalText("scope_note"),
        IncrementalFromSha = reader.OptionalText("incremental_from_sha"),
        PromptVersion = reader.OptionalText("prompt_version"),
        PrimaryVerifier = reader.OptionalText("primary_verifier"),
        FreshNoteId = reader.OptionalNumber("fresh_note_id"),
        ReplacesJobId = reader.OptionalId("replaces_job_id"),
        ReplacementOrdinal = checked((int)reader.Number("replacement_ordinal")),
        Attempt = checked((int)reader.Number("attempt")),
        CancelRequested = reader.Flag("cancel_requested"),
        CreatedAt = reader.Instant("created_at"),
        StartedAt = reader.OptionalInstant("started_at"),
        FinishedAt = reader.OptionalInstant("finished_at"),
        DeadlineAt = reader.OptionalInstant("deadline_at"),
        LeaseOwner = reader.OptionalText("lease_owner"),
        LeaseExpiresAt = reader.OptionalInstant("lease_expires_at"),
        Detail = reader.OptionalText("detail")
    };
}
