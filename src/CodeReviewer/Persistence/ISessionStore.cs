using CodeReviewer.Models;

namespace CodeReviewer.Persistence;

public interface ISessionStore
{
    /// <summary>
    /// Captures the latest accepted fresh request for a turn outside a job, after taking the session lock.
    /// Pass the returned key through to creation so a late session ID cannot undo a later reset.
    /// </summary>
    Task<SessionKey> CaptureResetAsync(SessionKey key, CancellationToken cancellationToken);

    Task<AgentSession?> GetActiveAsync(SessionKey key, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a new native session as active, or already retired if a fresh request overtook its creation.
    /// Throws <see cref="InvalidOperationException"/> when a different session is already active for the key.
    /// </summary>
    Task<AgentSession> CreateAsync(
        SessionKey key,
        AgentCli cli,
        string nativeSessionId,
        string workingDirectory,
        CancellationToken cancellationToken);

    /// <summary>Active and retired sessions, newest first.</summary>
    Task<IReadOnlyList<AgentSession>> ListAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);
}
