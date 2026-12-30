using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

internal sealed class PublicationStore(IDatabase database, TimeProvider time) : IPublicationStore
{
    private const string ForMergeRequest =
        "instance_key = $instance AND project_id = $project AND merge_request_iid = $iid";

    private static readonly RowMapper<PublicationIntent> Intents = new(
        "publication_intents",
        ["instance_key", "project_id", "merge_request_iid", "intent_key"],
        MapIntent);

    public async Task<PublicationIntent?> GetAsync(
        MergeRequestKey mergeRequest,
        string key,
        CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await FindAsync(connection, mergeRequest, key, cancellationToken);
    }

    public Task<PublicationIntent> BeginAsync(
        MergeRequestKey mergeRequest,
        string key,
        PublicationKind kind,
        string marker,
        CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        return database.WriteAsync(
            async (connection, _, token) =>
            {
                await connection.ExecuteAsync(
                    """
                    INSERT INTO publication_intents (
                        instance_key, project_id, merge_request_iid, intent_key, kind, marker, created_at, updated_at)
                    VALUES ($instance, $project, $iid, $key, $kind, $marker, $now, $now)
                    ON CONFLICT (instance_key, project_id, merge_request_iid, intent_key) DO NOTHING
                    """,
                    command => command
                        .With(mergeRequest)
                        .With("$key", key)
                        .With("$kind", kind)
                        .With("$marker", marker)
                        .With("$now", now),
                    token);
                return await FindAsync(connection, mergeRequest, key, token) ?? throw MissingIntent(mergeRequest, key);
            },
            cancellationToken);
    }

    public Task RecordAttemptAsync(MergeRequestKey mergeRequest, string key, CancellationToken cancellationToken) =>
        UpdateAsync(mergeRequest, key, "attempts = attempts + 1", static _ => { }, cancellationToken);

    public Task ConfirmAsync(
        MergeRequestKey mergeRequest,
        string key,
        string bodyHash,
        string? discussionId,
        long noteId,
        CancellationToken cancellationToken) =>
        UpdateAsync(
            mergeRequest,
            key,
            "body_hash = $hash, delivered = 1, discussion_id = $discussion, note_id = $note",
            command => command
                .With("$hash", bodyHash)
                .With("$discussion", discussionId)
                .With("$note", noteId),
            cancellationToken);

    /// <summary>The body hash is cleared too, so the new note is not skipped as unchanged.</summary>
    public Task ResetAsync(MergeRequestKey mergeRequest, string key, CancellationToken cancellationToken) =>
        UpdateAsync(
            mergeRequest,
            key,
            "body_hash = NULL, delivered = 0, discussion_id = NULL, note_id = NULL",
            static _ => { },
            cancellationToken);

    public Task<IReadOnlyList<PublicationIntent>> ListAsync(
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken) =>
        database.ListAsync(
            $"SELECT * FROM publication_intents WHERE {ForMergeRequest} ORDER BY created_at, intent_key",
            command => command.With(mergeRequest),
            Intents,
            cancellationToken);

    private static Task<PublicationIntent?> FindAsync(
        SqliteConnection connection,
        MergeRequestKey mergeRequest,
        string key,
        CancellationToken cancellationToken) =>
        connection.FindAsync(
            $"SELECT * FROM publication_intents WHERE {ForMergeRequest} AND intent_key = $key",
            command => command.With(mergeRequest).With("$key", key),
            Intents,
            cancellationToken);

    private async Task UpdateAsync(
        MergeRequestKey mergeRequest,
        string key,
        string assignments,
        Action<SqliteCommand> bind,
        CancellationToken cancellationToken)
    {
        int changed = await database.ExecuteAsync(
            $"""
            UPDATE publication_intents
            SET {assignments}, updated_at = $now
            WHERE {ForMergeRequest} AND intent_key = $key
            """,
            command => bind(command
                .With(mergeRequest)
                .With("$key", key)
                .With("$now", time.GetUtcNow())),
            cancellationToken);
        if (changed == 0)
        {
            throw MissingIntent(mergeRequest, key);
        }
    }

    private static InvalidOperationException MissingIntent(MergeRequestKey mergeRequest, string key) =>
        new($"No publication intent '{key}' was saved for {mergeRequest}. Begin it before sending the request.");

    private static PublicationIntent MapIntent(SqliteDataReader reader) => new(
        reader.MergeRequest(),
        reader.Text("intent_key"),
        reader.Name<PublicationKind>("kind"),
        reader.Text("marker"),
        reader.OptionalText("body_hash"),
        checked((int)reader.Number("attempts")),
        reader.Flag("delivered"),
        reader.OptionalText("discussion_id"),
        reader.OptionalNumber("note_id"));
}
