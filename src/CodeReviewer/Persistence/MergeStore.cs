namespace CodeReviewer.Persistence;

internal sealed class MergeStore(IDatabase database)
{
    private static readonly RowMapper<MergeRecord> Records = new(
        "reviewer_merges",
        ["instance_key", "project_id", "merge_request_iid"],
        reader => reader.Json<MergeRecord>("record"));

    public Task<MergeRecord?> GetAsync(MergeRequestKey key, CancellationToken cancellationToken) =>
        database.FindAsync(
            """
            SELECT * FROM reviewer_merges
            WHERE instance_key = $instance AND project_id = $project AND merge_request_iid = $iid
            """,
            command => command.With(key),
            Records,
            cancellationToken);

    public Task SaveAsync(MergeRequestKey key, MergeRecord record, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO reviewer_merges (instance_key, project_id, merge_request_iid, record)
            VALUES ($instance, $project, $iid, $record)
            ON CONFLICT (instance_key, project_id, merge_request_iid) DO UPDATE SET record = excluded.record
            """,
            command => command.With(key).With("$record", StoredJson.Write(record)),
            cancellationToken);
}
