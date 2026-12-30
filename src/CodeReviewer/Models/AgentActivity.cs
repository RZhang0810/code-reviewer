using System.Collections.Concurrent;

namespace CodeReviewer.Models;

/// <summary>
/// Keeps track of running model turns in memory so the console can show them. Nothing depends on it, and it is empty
/// after a restart.
/// </summary>
internal sealed class AgentActivity(TimeProvider timeProvider)
{
    private readonly ConcurrentDictionary<(Guid? JobId, MergeRequestKey MergeRequest, string Agent, AgentRole Role), AgentActivityEntry> _entries = new();
    private long _sequence;

    /// <summary>In the order in which the agents first appeared.</summary>
    public IReadOnlyList<AgentActivityEntry> List() => [.. _entries.Values.OrderBy(entry => entry.Sequence)];

    /// <summary>A follow-up turn of the same agent keeps its place and start time.</summary>
    public void Wait(AgentTurnRequest request, string displayName) => _entries.AddOrUpdate(
        KeyOf(request),
        _ => new AgentActivityEntry(
            Interlocked.Increment(ref _sequence),
            request.JobId,
            request.MergeRequest,
            request.AgentKey,
            displayName,
            request.Role,
            request.Effort,
            AgentActivityState.Waiting,
            null,
            null,
            null,
            request.IsSecondOpinion),
        (_, entry) => entry with
        {
            State = AgentActivityState.Waiting,
            FinishedAt = null,
            Problem = null,
            IsSecondOpinion = request.IsSecondOpinion
        });

    public void Start(AgentTurnRequest request)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        Update(request, entry => entry with { State = AgentActivityState.Working, StartedAt = entry.StartedAt ?? now });
    }

    /// <summary>Work outside a review disappears when it ends. Agents of a review stay until <see cref="Forget"/>.</summary>
    public void Finish(AgentTurnRequest request, bool succeeded, string? problem)
    {
        if (request.JobId is null)
        {
            _entries.TryRemove(KeyOf(request), out _);
            return;
        }

        DateTimeOffset now = timeProvider.GetUtcNow();
        Update(request, entry => entry with
        {
            State = succeeded ? AgentActivityState.Done : AgentActivityState.Failed,
            FinishedAt = now,
            Problem = problem
        });
    }

    /// <summary>Drops the agents of a job that ended or went back to the queue.</summary>
    public void Forget(Guid jobId)
    {
        foreach (var key in _entries.Keys.Where(key => key.JobId == jobId))
        {
            _entries.TryRemove(key, out _);
        }
    }

    private void Update(AgentTurnRequest request, Func<AgentActivityEntry, AgentActivityEntry> change)
    {
        var key = KeyOf(request);
        while (_entries.TryGetValue(key, out AgentActivityEntry? entry))
        {
            if (_entries.TryUpdate(key, change(entry), entry))
            {
                return;
            }
        }
    }

    private static (Guid? JobId, MergeRequestKey MergeRequest, string Agent, AgentRole Role) KeyOf(AgentTurnRequest request) =>
        (request.JobId, request.MergeRequest, request.AgentKey, request.Role);
}
