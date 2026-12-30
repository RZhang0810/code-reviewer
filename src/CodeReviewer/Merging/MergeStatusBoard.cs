using System.Collections.Concurrent;

namespace CodeReviewer.Merging;

/// <summary>
/// The latest merge status of each merge request for the summary. It is empty after a restart until the next look at
/// the merge request, because every status can be worked out again.
/// </summary>
internal sealed class MergeStatusBoard
{
    private readonly ConcurrentDictionary<MergeRequestKey, (RevisionIdentity Revision, MergeStatus Status)> _statuses = new();

    public MergeStatus? Find(MergeRequestKey key, RevisionIdentity? revision) =>
        _statuses.TryGetValue(key, out var entry) && entry.Revision == revision ? entry.Status : null;

    /// <summary>Returns true when the summary has to change. A null status removes the entry.</summary>
    public bool Set(MergeRequestKey key, RevisionIdentity revision, MergeStatus? status)
    {
        MergeStatus? before = Find(key, revision);
        if (status is null)
        {
            _statuses.TryRemove(key, out _);
        }
        else
        {
            _statuses[key] = (revision, status);
        }

        return before != status;
    }
}
