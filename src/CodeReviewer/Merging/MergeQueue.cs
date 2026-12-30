using System.Threading.Channels;

namespace CodeReviewer.Merging;

/// <summary>Approved merge requests that wait for a look. A merge request waits at most once.</summary>
internal sealed class MergeQueue
{
    private readonly Channel<MergeRequestKey> _channel = Channel.CreateUnbounded<MergeRequestKey>();
    private readonly HashSet<MergeRequestKey> _waiting = [];

    public void Add(MergeRequestKey key)
    {
        lock (_waiting)
        {
            if (_waiting.Add(key))
            {
                _channel.Writer.TryWrite(key);
            }
        }
    }

    public async Task<MergeRequestKey> TakeAsync(CancellationToken cancellationToken)
    {
        MergeRequestKey key = await _channel.Reader.ReadAsync(cancellationToken);
        lock (_waiting)
        {
            // Data can change from here on, so a new notification has to count again.
            _waiting.Remove(key);
        }

        return key;
    }
}
