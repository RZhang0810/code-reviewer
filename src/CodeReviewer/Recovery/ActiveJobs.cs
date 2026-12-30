using System.Collections.Concurrent;

namespace CodeReviewer.Recovery;

/// <summary>Cancellation handles of jobs running in this process, so a cancel command takes effect at once.</summary>
public sealed class ActiveJobs
{
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _jobs = new();

    public bool TryAdd(Guid jobId, CancellationTokenSource source) => _jobs.TryAdd(jobId, source);

    public void Remove(Guid jobId) => _jobs.TryRemove(jobId, out _);

    /// <summary>Signals the job when it runs here. The durable cancel flag covers every other case.</summary>
    public void Cancel(Guid jobId)
    {
        if (_jobs.TryGetValue(jobId, out CancellationTokenSource? source))
        {
            try
            {
                source.Cancel();
            }
            catch (ObjectDisposedException)
            {
                // The job finished between the lookup and the signal.
            }
        }
    }
}
