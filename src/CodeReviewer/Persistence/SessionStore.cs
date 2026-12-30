using CodeReviewer.Models;
using Microsoft.Data.Sqlite;

namespace CodeReviewer.Persistence;

/// <summary>Only a scheduled fresh request retires sessions. They are never deleted.</summary>
internal sealed class SessionStore(IDatabase database, TimeProvider time) : ISessionStore
{
    private const string ResetJobs =
        ReviewJobRows.ForMergeRequest + " AND fresh_note_id IS NOT NULL AND replacement_ordinal = 0";
    private static readonly RowMapper<AgentSession> Sessions = new("agent_sessions", ["id"], MapSession);

    public async Task<SessionKey> CaptureResetAsync(SessionKey key, CancellationToken cancellationToken)
    {
        long? sequence = await database.FindNumberAsync(
            $"SELECT MAX(sequence) FROM review_jobs WHERE {ResetJobs}",
            command => command.With(key.MergeRequest),
            cancellationToken);
        return key with { ResetSequence = sequence ?? 0 };
    }

    public async Task<AgentSession?> GetActiveAsync(SessionKey key, CancellationToken cancellationToken)
    {
        await using SqliteConnection connection = await database.OpenAsync(cancellationToken);
        return await FindActiveAsync(connection, key, cancellationToken);
    }

    /// <summary>Saving the session that is already active again returns it unchanged.</summary>
    public Task<AgentSession> CreateAsync(
        SessionKey key,
        AgentCli cli,
        string nativeSessionId,
        string workingDirectory,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(nativeSessionId);
        DateTimeOffset now = time.GetUtcNow();
        return database.WriteAsync(
            async (connection, _, token) =>
            {
                AgentSession? active = await FindActiveAsync(connection, key, token);
                if (active is null)
                {
                    return await InsertAsync(connection, key, cli, nativeSessionId, workingDirectory, now, token);
                }

                bool isSame = active.Cli == cli
                    && string.Equals(active.NativeSessionId, nativeSessionId, StringComparison.Ordinal);
                return isSame
                    ? active
                    : throw new InvalidOperationException(
                        $"Agent '{key.AgentKey}' already has another active {key.Role} session for {key.MergeRequest}.");
            },
            cancellationToken);
    }

    public Task<IReadOnlyList<AgentSession>> ListAsync(
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken) =>
        database.ListAsync(
            """
            SELECT *
            FROM agent_sessions
            WHERE instance_key = $instance AND project_id = $project AND merge_request_iid = $iid
            ORDER BY id DESC
            """,
            command => command.With(mergeRequest),
            Sessions,
            cancellationToken);

    private static Task<AgentSession?> FindActiveAsync(
        SqliteConnection connection,
        SessionKey key,
        CancellationToken cancellationToken) =>
        connection.FindAsync(
            """
            SELECT *
            FROM agent_sessions
            WHERE instance_key = $instance
              AND project_id = $project
              AND merge_request_iid = $iid
              AND agent_key = $agent
              AND profile_directory = $profile
              AND role = $role
              AND retired_at IS NULL
            """,
            command => BindKey(command, key),
            Sessions,
            cancellationToken);

    private static async Task<AgentSession> InsertAsync(
        SqliteConnection connection,
        SessionKey key,
        AgentCli cli,
        string nativeSessionId,
        string workingDirectory,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // Scheduling and this insert are both write transactions. Whichever commits second sees the other.
        long? retiredBy = key.ResetSequence is long sequence
            ? await connection.FindNumberAsync(
                $"""
                SELECT fresh_note_id FROM review_jobs
                WHERE {ResetJobs} AND sequence > $sequence
                ORDER BY sequence LIMIT 1
                """,
                command => command.With(key.MergeRequest).With("$sequence", sequence),
                cancellationToken)
            : null;
        AgentSession? stored = await connection.FindAsync(
            """
            INSERT INTO agent_sessions (
                instance_key, project_id, merge_request_iid, agent_key, profile_directory, role, cli,
                native_session_id, working_directory, created_at, retired_at, retired_by_note_id)
            VALUES (
                $instance, $project, $iid, $agent, $profile, $role, $cli,
                $nativeId, $workingDirectory, $now, CASE WHEN $retiredBy IS NOT NULL THEN $now END, $retiredBy)
            RETURNING *
            """,
            command => BindKey(command, key)
                .With("$cli", cli)
                .With("$nativeId", nativeSessionId)
                .With("$workingDirectory", workingDirectory)
                .With("$retiredBy", retiredBy)
                .With("$now", now),
            Sessions,
            cancellationToken);
        return stored ?? throw new InvalidOperationException($"The session for {key.MergeRequest} was not stored.");
    }

    private static SqliteCommand BindKey(SqliteCommand command, SessionKey key) => command
        .With(key.MergeRequest)
        .With("$agent", key.AgentKey)
        .With("$profile", key.ProfileDirectory)
        .With("$role", key.Role);

    private static AgentSession MapSession(SqliteDataReader reader) => new(
        reader.Number("id"),
        new SessionKey(
            reader.MergeRequest(),
            reader.Text("agent_key"),
            reader.Text("profile_directory"),
            reader.Name<AgentRole>("role")),
        reader.Name<AgentCli>("cli"),
        reader.Text("native_session_id"),
        reader.Text("working_directory"),
        reader.Instant("created_at"),
        reader.OptionalInstant("retired_at"),
        reader.OptionalNumber("retired_by_note_id"));
}
