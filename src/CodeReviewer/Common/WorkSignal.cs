namespace CodeReviewer.Common;

/// <summary>Wakes one waiting worker early. Missed or extra signals are harmless because workers also poll storage.</summary>
public abstract class WorkSignal
{
    private readonly SemaphoreSlim _signal = new(0, 1);

    public void Notify()
    {
        lock (_signal)
        {
            if (_signal.CurrentCount == 0)
            {
                _signal.Release();
            }
        }
    }

    /// <summary>Returns after a signal or after <paramref name="maximum"/>, whichever comes first.</summary>
    public Task WaitAsync(TimeSpan maximum, CancellationToken cancellationToken) =>
        _signal.WaitAsync(maximum, cancellationToken);
}
