using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>
/// Durable inbox. A worker that lost its lease changes nothing: the late call is logged and ignored, because another
/// worker already owns the entry and processing is safe to repeat.
/// </summary>
internal sealed class InboxStore(IDatabase database, TimeProvider time, ILogger<InboxStore> logger) : IInboxStore
{
    private const string OwnedEntry =
        "id = $id AND state = 'Leased' AND lease_owner = $owner AND lease_expires_at > $now";

    private static readonly RowMapper<InboxEntry> Entries = new("inbox_entries", ["id"], MapEntry);

    public Task<InboxAcceptance> AcceptAsync(NewInboxEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Kind == InboxKind.Command
            && (entry.MergeRequestIid is null || entry.NoteId is null || entry.AuthorId is null))
        {
            throw new ArgumentException("A command needs a merge request, a note and an author.", nameof(entry));
        }

        return database.WriteAsync(
            async (connection, _, token) =>
            {
                DateTimeOffset now = time.GetUtcNow();
                if (!await AddDeliveryAsync(connection, entry, now, token))
                {
                    return InboxAcceptance.DuplicateDelivery;
                }

                if (entry.Kind == InboxKind.Command)
                {
                    if (!await AddCommandAsync(connection, entry, now, token))
                    {
                        return InboxAcceptance.DuplicateCommand;
                    }
                }
                else if (await IsRefreshPendingAsync(connection, entry, token))
                {
                    return InboxAcceptance.Accepted;
                }

                await InsertAsync(connection, entry, now, token);
                return InboxAcceptance.Accepted;
            },
            cancellationToken);
    }

    /// <summary>
    /// Wait for older unfinished entries, including deferred ones, and for newer live leases on the same merge
    /// request. Ignore released questions in both checks. Refreshes only block other refreshes.
    /// </summary>
    public Task<InboxEntry?> LeaseNextAsync(
        string owner,
        TimeSpan lease,
        bool includeQuestions,
        CancellationToken cancellationToken) =>
        database.ExecuteReturningAsync(
            """
            UPDATE inbox_entries
            SET state = 'Leased',
                lease_owner = $owner,
                lease_expires_at = $expires,
                attempts = attempts + 1
            WHERE id =
            (
                SELECT entry.id
                FROM inbox_entries AS entry
                WHERE entry.state IN ('Pending', 'Leased')
                  AND ((entry.state = 'Pending' AND entry.not_before <= $now
                        AND (entry.holds_order = 1 OR $includeQuestions))
                       OR (entry.state = 'Leased' AND entry.lease_expires_at <= $now))
                  AND NOT EXISTS
                  (
                      SELECT 1
                      FROM inbox_entries AS other
                      WHERE other.instance_key = entry.instance_key
                        AND other.project_id = entry.project_id
                        AND other.merge_request_iid = entry.merge_request_iid
                        AND other.state IN ('Pending', 'Leased')
                        AND other.holds_order = 1
                        AND (other.id < entry.id
                             OR (other.id > entry.id AND other.state = 'Leased' AND other.lease_expires_at > $now))
                        AND (other.kind = 'Command' OR entry.kind = 'Refresh')
                  )
                ORDER BY entry.id
                LIMIT 1
            )
            RETURNING *
            """,
            command =>
            {
                DateTimeOffset now = time.GetUtcNow();
                command
                    .With("$owner", owner)
                    .With("$includeQuestions", includeQuestions)
                    .With("$expires", now + lease)
                    .With("$now", now);
            },
            Entries,
            cancellationToken);

    public Task<bool> ReleaseOrderAsync(long id, string owner, CancellationToken cancellationToken) =>
        UpdateOwnedAsync(id, owner, "holds_order = 0", static _ => { }, cancellationToken);

    public Task RenewAsync(long id, string owner, TimeSpan lease, CancellationToken cancellationToken) =>
        UpdateOwnedAsync(
            id,
            owner,
            "lease_expires_at = $expires",
            command => command.With("$expires", time.GetUtcNow() + lease),
            cancellationToken);

    public Task CompleteAsync(long id, string owner, string result, CancellationToken cancellationToken) =>
        FinishAsync(id, owner, "Completed", result, cancellationToken);

    public Task DeferAsync(
        long id,
        string owner,
        DateTimeOffset notBefore,
        string reason,
        CancellationToken cancellationToken) =>
        UpdateOwnedAsync(
            id,
            owner,
            """
            state = 'Pending',
            not_before = $notBefore,
            lease_owner = NULL,
            lease_expires_at = NULL,
            detail = $reason
            """,
            command => command
                .With("$notBefore", notBefore)
                .With("$reason", reason),
            cancellationToken);

    public Task FailAsync(long id, string owner, string reason, CancellationToken cancellationToken) =>
        FinishAsync(id, owner, "Failed", reason, cancellationToken);

    public async Task<bool> IsCommandKnownAsync(ProjectKey project, long noteId, CancellationToken cancellationToken)
    {
        long? known = await database.FindNumberAsync(
            """
            SELECT 1
            FROM command_keys
            WHERE instance_key = $instance AND project_id = $project AND note_id = $note
            """,
            command => command.With(project).With("$note", noteId),
            cancellationToken);
        return known is not null;
    }

    /// <summary>Delivery keys are deleted at the same age, unless their entry is still waiting.</summary>
    public Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken cancellationToken) =>
        database.WriteAsync(
            async (connection, _, token) =>
            {
                int deleted = await connection.ExecuteAsync(
                    "DELETE FROM inbox_entries WHERE state IN ('Completed', 'Failed') AND finished_at < $limit",
                    command => command.With("$limit", olderThan),
                    token);
                await connection.ExecuteAsync(
                    """
                    DELETE FROM inbox_deliveries
                    WHERE received_at < $limit
                      AND NOT EXISTS
                      (
                          SELECT 1
                          FROM inbox_entries AS entry
                          WHERE entry.instance_key = inbox_deliveries.instance_key
                            AND entry.project_id = inbox_deliveries.project_id
                            AND entry.delivery_key = inbox_deliveries.delivery_key
                            AND entry.state IN ('Pending', 'Leased')
                      )
                    """,
                    command => command.With("$limit", olderThan),
                    token);
                return deleted;
            },
            cancellationToken);

    private static async Task<bool> AddDeliveryAsync(
        SqliteConnection connection,
        NewInboxEntry entry,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        int added = await connection.ExecuteAsync(
            """
            INSERT INTO inbox_deliveries (instance_key, project_id, delivery_key, received_at)
            VALUES ($instance, $project, $delivery, $now)
            ON CONFLICT (instance_key, project_id, delivery_key) DO NOTHING
            """,
            command => command
                .With(entry.Project)
                .With("$delivery", entry.DeliveryKey)
                .With("$now", now),
            cancellationToken);
        return added == 1;
    }

    private static async Task<bool> AddCommandAsync(
        SqliteConnection connection,
        NewInboxEntry entry,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        int added = await connection.ExecuteAsync(
            """
            INSERT INTO command_keys (instance_key, project_id, note_id, accepted_at)
            VALUES ($instance, $project, $note, $now)
            ON CONFLICT (instance_key, project_id, note_id) DO NOTHING
            """,
            command => command
                .With(entry.Project)
                .With("$note", entry.NoteId)
                .With("$now", now),
            cancellationToken);
        return added == 1;
    }

    /// <summary>
    /// True when a waiting refresh will read the same data later anyway. A refresh that is already leased does not
    /// count, because it may have read GitLab before this event.
    /// </summary>
    private static async Task<bool> IsRefreshPendingAsync(
        SqliteConnection connection,
        NewInboxEntry entry,
        CancellationToken cancellationToken)
    {
        long? pending = await connection.FindNumberAsync(
            """
            SELECT 1
            FROM inbox_entries
            WHERE instance_key = $instance
              AND project_id = $project
              AND merge_request_iid IS $iid
              AND (merge_request_iid IS NOT NULL OR (pipeline_id IS $pipeline AND commit_sha IS $commit))
              AND kind = 'Refresh'
              AND state = 'Pending'
            LIMIT 1
            """,
            command => command
                .With(entry.Project)
                .With("$iid", entry.MergeRequestIid)
                .With("$pipeline", entry.PipelineId)
                .With("$commit", entry.CommitSha),
            cancellationToken);
        return pending is not null;
    }

    private static Task<int> InsertAsync(
        SqliteConnection connection,
        NewInboxEntry entry,
        DateTimeOffset now,
        CancellationToken cancellationToken) =>
        connection.ExecuteAsync(
            """
            INSERT INTO inbox_entries (
                instance_key, project_id, delivery_key, kind, merge_request_iid, note_id, author_id, pipeline_id,
                commit_sha, occurred_at, received_at, state, not_before)
            VALUES (
                $instance, $project, $delivery, $kind, $iid, $note, $author, $pipeline,
                $commit, $occurred, $now, 'Pending', $now)
            """,
            command => command
                .With(entry.Project)
                .With("$delivery", entry.DeliveryKey)
                .With("$kind", entry.Kind)
                .With("$iid", entry.MergeRequestIid)
                .With("$note", entry.NoteId)
                .With("$author", entry.AuthorId)
                .With("$pipeline", entry.PipelineId)
                .With("$commit", entry.CommitSha)
                .With("$occurred", entry.OccurredAt)
                .With("$now", now),
            cancellationToken);

    private Task FinishAsync(long id, string owner, string state, string detail, CancellationToken cancellationToken) =>
        UpdateOwnedAsync(
            id,
            owner,
            """
            state = $state,
            finished_at = $now,
            lease_owner = NULL,
            lease_expires_at = NULL,
            detail = $detail
            """,
            command => command
                .With("$state", state)
                .With("$detail", detail),
            cancellationToken);

    private async Task<bool> UpdateOwnedAsync(
        long id,
        string owner,
        string assignments,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken)
    {
        int changed = await database.ExecuteAsync(
            $"UPDATE inbox_entries SET {assignments} WHERE {OwnedEntry}",
            command => bind(command
                .With("$id", id)
                .With("$owner", owner)
                .With("$now", time.GetUtcNow())),
            cancellationToken);
        if (changed == 0)
        {
            logger.LogWarning("Inbox entry {EntryId} is no longer leased by this worker, so the change was ignored.", id);
        }

        return changed == 1;
    }

    private static InboxEntry MapEntry(SqliteDataReader reader)
    {
        NewInboxEntry data = new(
            reader.Project(),
            reader.Text("delivery_key"),
            reader.Name<InboxKind>("kind"),
            reader.OptionalNumber("merge_request_iid"),
            reader.OptionalNumber("note_id"),
            reader.OptionalNumber("author_id"),
            reader.OptionalNumber("pipeline_id"),
            reader.OptionalText("commit_sha"),
            reader.Instant("occurred_at"));
        return new InboxEntry(
            reader.Number("id"),
            data,
            checked((int)reader.Number("attempts")),
            reader.Instant("received_at"),
            reader.Flag("holds_order"));
    }
}
