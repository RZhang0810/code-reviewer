namespace CodeReviewer.Hosting;

/// <summary>Keeps the newest log entries for the dashboard, which owns the screen while it is open.</summary>
internal sealed class LogBuffer
{
    public const int Capacity = 500;

    private readonly Lock _gate = new();
    private readonly Queue<LogLine> _lines = new();

    public void Add(LogLine line)
    {
        lock (_gate)
        {
            if (_lines.Count == Capacity)
            {
                _lines.Dequeue();
            }

            _lines.Enqueue(line);
        }
    }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<LogLine> Read()
    {
        lock (_gate)
        {
            return [.. _lines];
        }
    }
}
