namespace CodeReviewer.GitLab;

/// <summary>
/// The rate-limit pause of one project. All clients of that project share it, so parallel requests wait together while
/// other projects continue.
/// </summary>
internal sealed class RateLimitGate(TimeProvider timeProvider)
{
    private const int MaximumJitterMilliseconds = 1000;

    private readonly Lock _lock = new();
    private long _pausedAt;
    private TimeSpan _pause = TimeSpan.Zero;

    /// <summary>Starts a pause, or extends the current one when it would end earlier.</summary>
    public void Pause(TimeSpan duration)
    {
        lock (_lock)
        {
            if (duration > Remaining())
            {
                _pausedAt = timeProvider.GetTimestamp();
                _pause = duration;
            }
        }
    }

    /// <summary>
    /// Waits until requests are allowed and returns null. Returns the remaining pause without waiting for it when it
    /// ends after <paramref name="maximumWait"/>.
    /// </summary>
    public async Task<TimeSpan?> WaitAsync(TimeSpan maximumWait, CancellationToken cancellationToken)
    {
        long startedAt = timeProvider.GetTimestamp();
        while (true)
        {
            TimeSpan remaining = ReadRemaining();
            if (remaining <= TimeSpan.Zero)
            {
                return null;
            }

            if (timeProvider.GetElapsedTime(startedAt) + remaining > maximumWait)
            {
                return remaining;
            }

            // Spreads the waiting requests out, so they do not all arrive when the pause ends.
            TimeSpan jitter = TimeSpan.FromMilliseconds(Random.Shared.Next(MaximumJitterMilliseconds));
            await Task.Delay(remaining + jitter, timeProvider, cancellationToken);
        }
    }

    private TimeSpan ReadRemaining()
    {
        lock (_lock)
        {
            return Remaining();
        }
    }

    private TimeSpan Remaining() => _pause - timeProvider.GetElapsedTime(_pausedAt);
}
