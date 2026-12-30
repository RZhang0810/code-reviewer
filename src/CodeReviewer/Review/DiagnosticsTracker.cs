namespace CodeReviewer.Review;

/// <summary>A running set of diagnostics. Disposing it stops the work and waits for it, so the checkout can be released.</summary>
internal sealed class DiagnosticsTracker : IAsyncDisposable
{
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _stop;
    private readonly Task<DiagnosticsReport> _work;

    public DiagnosticsTracker(
        Func<CancellationToken, Task<DiagnosticsReport>> work,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        _time = time;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        _work = work(_stop.Token);
    }

    /// <summary>Returns the report, or null when it is not ready within the limit.</summary>
    public async Task<DiagnosticsReport?> WaitAsync(TimeSpan limit, CancellationToken cancellationToken)
    {
        if (_work.IsCompleted || limit <= TimeSpan.Zero)
        {
            return _work.IsCompleted ? await _work : null;
        }

        try
        {
            return await _work.WaitAsync(limit, _time, cancellationToken);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        try
        {
            await _work;
        }
        catch (Exception)
        {
            // The work was told to stop, so any failure now only means that it stopped. It must not hide the reason why
            // the review itself ended.
        }

        _stop.Dispose();
    }
}
