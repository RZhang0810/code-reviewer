namespace CodeReviewer.Publication;

/// <summary>Lets one writer at a time work on a merge request. Unused locks are removed. Not reentrant.</summary>
internal sealed class MergeRequestLocks
{
    private readonly Dictionary<MergeRequestKey, Entry> _entries = [];

    public async Task<IDisposable> AcquireAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken)
    {
        Entry entry = Join(mergeRequest);
        try
        {
            await entry.Gate.WaitAsync(cancellationToken);
        }
        catch
        {
            Leave(mergeRequest, entry);
            throw;
        }

        return new Releaser(this, mergeRequest, entry);
    }

    private Entry Join(MergeRequestKey mergeRequest)
    {
        lock (_entries)
        {
            if (!_entries.TryGetValue(mergeRequest, out Entry? entry))
            {
                entry = new Entry();
                _entries.Add(mergeRequest, entry);
            }

            entry.Users++;
            return entry;
        }
    }

    private void Leave(MergeRequestKey mergeRequest, Entry entry)
    {
        lock (_entries)
        {
            entry.Users--;
            if (entry.Users == 0)
            {
                _entries.Remove(mergeRequest);
                entry.Gate.Dispose();
            }
        }
    }

    private sealed class Entry
    {
        public SemaphoreSlim Gate { get; } = new(1, 1);
        public int Users { get; set; }
    }

    private sealed class Releaser(MergeRequestLocks owner, MergeRequestKey mergeRequest, Entry entry) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                entry.Gate.Release();
                owner.Leave(mergeRequest, entry);
            }
        }
    }
}
