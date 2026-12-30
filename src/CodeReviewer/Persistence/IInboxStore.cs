namespace CodeReviewer.Persistence;

public interface IInboxStore
{
    /// <summary>
    /// Stores the entry and its deduplication keys in one transaction. Deliveries are unique by project and delivery
    /// key. Commands are also unique by project and note ID.
    /// </summary>
    Task<InboxAcceptance> AcceptAsync(NewInboxEntry entry, CancellationToken cancellationToken);

    /// <summary>
    /// Leases the oldest due entry. Commands on one merge request keep their order until identified as questions.
    /// Refreshes never block commands. When <paramref name="includeQuestions"/> is false, skip pending released
    /// questions. Expired leases can still be reclaimed subject to ordering.
    /// </summary>
    Task<InboxEntry?> LeaseNextAsync(
        string owner,
        TimeSpan lease,
        bool includeQuestions,
        CancellationToken cancellationToken);

    /// <summary>
    /// Records that this command is a question, allowing later entries to proceed even if the question is deferred.
    /// Returns false if the worker no longer owns the lease.
    /// </summary>
    Task<bool> ReleaseOrderAsync(long id, string owner, CancellationToken cancellationToken);

    Task RenewAsync(long id, string owner, TimeSpan lease, CancellationToken cancellationToken);

    Task CompleteAsync(long id, string owner, string result, CancellationToken cancellationToken);

    /// <summary>Releases the entry for another attempt at a later time.</summary>
    Task DeferAsync(long id, string owner, DateTimeOffset notBefore, string reason, CancellationToken cancellationToken);

    /// <summary>Stops processing after a permanent failure and keeps the entry as a record.</summary>
    Task FailAsync(long id, string owner, string reason, CancellationToken cancellationToken);

    /// <summary>True when this comment was already accepted.</summary>
    Task<bool> IsCommandKnownAsync(ProjectKey project, long noteId, CancellationToken cancellationToken);

    /// <summary>Deletes finished entries older than the limit but keeps the command deduplication keys.</summary>
    Task<int> PruneAsync(DateTimeOffset olderThan, CancellationToken cancellationToken);
}
