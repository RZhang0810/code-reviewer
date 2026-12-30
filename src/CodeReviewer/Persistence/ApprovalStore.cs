namespace CodeReviewer.Persistence;

internal sealed class ApprovalStore(IDatabase database)
{
    private static readonly RowMapper<ApprovalRecord> Records = new(
        "reviewer_approvals",
        ["instance_key", "project_id", "merge_request_iid", "bot_id"],
        reader => reader.Json<ApprovalRecord>("record"));

    public Task<ApprovalRecord?> GetAsync(MergeRequestKey key, long botId, CancellationToken cancellationToken) =>
        database.FindAsync(
            """
            SELECT * FROM reviewer_approvals
            WHERE instance_key = $instance AND project_id = $project AND merge_request_iid = $iid AND bot_id = $bot
            """,
            command => command.With(key).With("$bot", botId),
            Records,
            cancellationToken);

    public Task SaveAsync(MergeRequestKey key, long botId, ApprovalRecord record, CancellationToken cancellationToken) =>
        database.ExecuteAsync(
            """
            INSERT INTO reviewer_approvals (instance_key, project_id, merge_request_iid, bot_id, record)
            VALUES ($instance, $project, $iid, $bot, $record)
            ON CONFLICT (instance_key, project_id, merge_request_iid, bot_id) DO UPDATE SET record = excluded.record
            """,
            command => command.With(key).With("$bot", botId).With("$record", StoredJson.Write(record)),
            cancellationToken);
}
