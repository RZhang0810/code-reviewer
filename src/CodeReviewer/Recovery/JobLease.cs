using CodeReviewer.Persistence;

namespace CodeReviewer.Recovery;

/// <summary>
/// A leased job in this process. It renews the lease in the background and cancels the work when the host stops, the
/// deadline passes, the job is cancelled or the lease is lost.
/// </summary>
internal sealed class JobLease : IAsyncDisposable
{
    // A timer cannot wait much longer than this, and no sensible deadline is further away.
    private static readonly TimeSpan LongestTimer = TimeSpan.FromDays(30);

    private readonly IJobStore _jobs;
    private readonly string _owner;
    private readonly TimeSpan _duration;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly CancellationToken _stopping;
    private readonly CancellationTokenSource _deadline;
    private readonly CancellationTokenSource _renewal = new();
    private readonly Task _renewing;
    private volatile ReviewJob _current;
    private volatile bool _lost;

    public JobLease(
        ReviewJob job,
        DateTimeOffset deadline,
        IJobStore jobs,
        string owner,
        TimeSpan duration,
        TimeProvider time,
        ILogger logger,
        CancellationToken stopping)
    {
        Job = job;
        _current = job;
        Deadline = deadline;
        StartedAt = time.GetUtcNow();
        _jobs = jobs;
        _owner = owner;
        _duration = duration;
        _time = time;
        _logger = logger;
        _stopping = stopping;
        _deadline = new CancellationTokenSource(Clamp(deadline - StartedAt), time);
        Work = CancellationTokenSource.CreateLinkedTokenSource(stopping, _deadline.Token);
        Token = Work.Token;
        _renewing = RenewAsync();
    }

    /// <summary>The job as it was when it was leased.</summary>
    public ReviewJob Job { get; }

    /// <summary>The newest state read since then.</summary>
    public ReviewJob Current
    {
        get => _current;
        set => _current = value;
    }

    public DateTimeOffset Deadline { get; }
    public DateTimeOffset StartedAt { get; }

    /// <summary>Cancelling this stops the work of this job only.</summary>
    public CancellationTokenSource Work { get; }

    /// <summary>Remains readable after disposal, unlike the token of a disposed source.</summary>
    public CancellationToken Token { get; }
    public bool IsLost => _lost;
    public bool IsPastDeadline => _deadline.IsCancellationRequested || _time.GetUtcNow() >= Deadline;
    public bool IsHostStopping => _stopping.IsCancellationRequested;

    /// <summary>Ends the renewal before a final change, so the end of the job is not mistaken for a lost lease.</summary>
    public async Task StopRenewingAsync()
    {
        await _renewal.CancelAsync();
        await _renewing;
    }

    public async ValueTask DisposeAsync()
    {
        await StopRenewingAsync();
        Work.Dispose();
        _deadline.Dispose();
        _renewal.Dispose();
    }

    private static TimeSpan Clamp(TimeSpan remaining)
    {
        if (remaining <= TimeSpan.Zero)
        {
            return TimeSpan.Zero;
        }

        return remaining < LongestTimer ? remaining : LongestTimer;
    }

    private async Task RenewAsync()
    {
        TimeSpan interval = _duration / 3;
        TimeSpan wait = interval;
        DateTimeOffset expiresAt = StartedAt + _duration;
        try
        {
            while (true)
            {
                await Task.Delay(wait, _time, _renewal.Token);
                DateTimeOffset requestedAt = _time.GetUtcNow();
                if (await TryRenewAsync())
                {
                    expiresAt = requestedAt + _duration;
                    wait = interval;
                }
                else if (_lost || _time.GetUtcNow() >= expiresAt)
                {
                    _lost = true;
                    await CancelWorkAsync();
                    return;
                }
                else
                {
                    wait = interval / 4;
                }
            }
        }
        catch (Exception) when (_renewal.IsCancellationRequested)
        {
            // The job ended. Whatever interrupted the last renewal no longer matters.
        }
    }

    /// <summary>Returns false after a storage error or a lost lease. Only the second one sets the lost flag.</summary>
    private async Task<bool> TryRenewAsync()
    {
        try
        {
            ReviewJob? current = await _jobs.RenewAsync(Job.Id, _owner, _duration, _renewal.Token);
            if (current is null)
            {
                _lost = true;
                return false;
            }

            _current = current;
            if (current.CancelRequested)
            {
                await CancelWorkAsync();
            }

            return true;
        }
        catch (Exception exception) when (!_renewal.IsCancellationRequested)
        {
            _logger.LogWarning(
                "The lease of the review for {MergeRequest} could not be renewed ({Error}).",
                Job.MergeRequest,
                exception.GetType().Name);
            return false;
        }
    }

    private async Task CancelWorkAsync()
    {
        try
        {
            await Work.CancelAsync();
        }
        catch (AggregateException exception)
        {
            // A failing cancellation callback must not stop the renewal.
            _logger.LogWarning(
                "A cancellation callback failed for {MergeRequest} ({Error}).",
                Job.MergeRequest,
                exception.GetBaseException().GetType().Name);
        }
    }
}
