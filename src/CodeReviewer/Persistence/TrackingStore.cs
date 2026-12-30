using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

internal sealed class TrackingStore(IDatabase database, TimeProvider time) : ITrackingStore
{
    private const string Cutover = "cutover_at";

    private static readonly RowMapper<TrackedMergeRequest> Tracked = new(
        "tracked_merge_requests",
        ["instance_key", "project_id", "merge_request_iid"],
        reader => new TrackedMergeRequest(
            reader.MergeRequest(),
            reader.Flag("closed"),
            reader.Flag("checkout_present"),
            reader.OptionalText("checkout_problem"),
            reader.OptionalJson<MergeRequestSnapshot>("snapshot"),
            reader.OptionalInstant("gitlab_updated_at"),
            reader.Instant("created_at")));

    /// <summary>Concurrent first calls return the value of whichever stored it.</summary>
    public async Task<DateTimeOffset> GetOrCreateCutoverAsync(CancellationToken cancellationToken)
    {
        await using (SqliteConnection connection = await database.OpenAsync(cancellationToken))
        {
            if (await FindCutoverAsync(connection, cancellationToken) is long existing)
            {
                return DateTimeOffset.FromUnixTimeMilliseconds(existing);
            }
        }

        DateTimeOffset now = time.GetUtcNow();
        long stored = await database.WriteAsync(
            async (connection, _, token) =>
            {
                await connection.ExecuteAsync(
                    "INSERT INTO app_state (name, value) VALUES ($name, $now) ON CONFLICT (name) DO NOTHING",
                    command => command.With("$name", Cutover).With("$now", now),
                    token);
                return await FindCutoverAsync(connection, token)
                    ?? throw new InvalidOperationException("The cutover time was not stored.");
            },
            cancellationToken);
        return DateTimeOffset.FromUnixTimeMilliseconds(stored);
    }

    public async Task<DateTimeOffset> GetProjectCutoverAsync(ProjectKey project, CancellationToken cancellationToken)
    {
        long cutover = await database.FindNumberAsync(
            "SELECT cutover_at FROM sync_cursors WHERE instance_key = $instance AND project_id = $project",
            command => command.With(project),
            cancellationToken) ?? throw new InvalidOperationException("The project has no initial cursor.");
        return DateTimeOffset.FromUnixTimeMilliseconds(cutover);
    }

    public async Task<DateTimeOffset?> GetCursorAsync(ProjectKey project, CancellationToken cancellationToken)
    {
        long? position = await database.FindNumberAsync(
            "SELECT position FROM sync_cursors WHERE instance_key = $instance AND project_id = $project",
            command => command.With(project),
            cancellationToken);
        return position is long value ? DateTimeOffset.FromUnixTimeMilliseconds(value) : null;
    }

    public Task AdvanceCursorAsync(ProjectKey project, DateTimeOffset value, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO sync_cursors (instance_key, project_id, cutover_at, position)
            VALUES ($instance, $project, $position, $position)
            ON CONFLICT (instance_key, project_id) DO UPDATE
            SET position = excluded.position
            WHERE excluded.position > sync_cursors.position
            """,
            command => command.With(project).With("$position", value),
            cancellationToken);

    public Task TrackAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken) =>
        SetClosedAsync(mergeRequest, closed: false, cancellationToken);

    public Task<TrackedMergeRequest?> GetAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken) =>
        database.FindAsync(
            """
            SELECT *
            FROM tracked_merge_requests
            WHERE instance_key = $instance AND project_id = $project AND merge_request_iid = $iid
            """,
            command => command.With(mergeRequest),
            Tracked,
            cancellationToken);

    public Task<IReadOnlyList<TrackedMergeRequest>> ListAsync(
        ProjectKey project,
        CancellationToken cancellationToken) =>
        database.ListAsync(
            """
            SELECT *
            FROM tracked_merge_requests
            WHERE instance_key = $instance AND project_id = $project AND (closed = 0 OR checkout_present = 1)
            ORDER BY merge_request_iid
            """,
            command => command.With(project),
            Tracked,
            cancellationToken);

    public Task SetClosedAsync(MergeRequestKey mergeRequest, bool closed, CancellationToken cancellationToken) =>
        SaveAsync(
            mergeRequest,
            "closed = $closed",
            command => command.With("$closed", closed),
            cancellationToken);

    public Task SetCheckoutAsync(
        MergeRequestKey mergeRequest,
        bool present,
        string? problem,
        CancellationToken cancellationToken) =>
        SaveAsync(
            mergeRequest,
            "checkout_present = $present, checkout_problem = $problem",
            command => command.With("$present", present).With("$problem", problem),
            cancellationToken);

    public Task SetSnapshotAsync(
        MergeRequestKey mergeRequest,
        MergeRequestSnapshot snapshot,
        DateTimeOffset? gitLabUpdatedAt,
        CancellationToken cancellationToken) =>
        SaveAsync(
            mergeRequest,
            "snapshot = $snapshot, gitlab_updated_at = $updated",
            command => command
                .With("$snapshot", StoredJson.Write(snapshot))
                .With("$updated", gitLabUpdatedAt),
            cancellationToken);

    private static Task<long?> FindCutoverAsync(SqliteConnection connection, CancellationToken cancellationToken) =>
        connection.FindNumberAsync(
            "SELECT value FROM app_state WHERE name = $name",
            command => command.With("$name", Cutover),
            cancellationToken);

    /// <summary>
    /// Creates the row when it is missing, so that a checkout that exists on disk is never lost because the merge
    /// request was not tracked yet.
    /// </summary>
    private Task SaveAsync(
        MergeRequestKey mergeRequest,
        string assignments,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        return database.WriteAsync(
            async (connection, _, token) =>
            {
                await connection.ExecuteAsync(
                    """
                    INSERT INTO tracked_merge_requests (instance_key, project_id, merge_request_iid, created_at)
                    VALUES ($instance, $project, $iid, $now)
                    ON CONFLICT (instance_key, project_id, merge_request_iid) DO NOTHING
                    """,
                    command => command.With(mergeRequest).With("$now", now),
                    token);
                return await connection.ExecuteAsync(
                    $"""
                    UPDATE tracked_merge_requests
                    SET {assignments}
                    WHERE instance_key = $instance AND project_id = $project AND merge_request_iid = $iid
                    """,
                    command => bind(command.With(mergeRequest)),
                    token);
            },
            cancellationToken);
    }
}
