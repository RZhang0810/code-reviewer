namespace CodeReviewer.Persistence;

/// <summary>Tracked merge requests, synchronization cursors and the cutover time.</summary>
public interface ITrackingStore
{
    /// <summary>
    /// Returns the cutover time and stores it on the first call. Comments created before it are never processed.
    /// </summary>
    Task<DateTimeOffset> GetOrCreateCutoverAsync(CancellationToken cancellationToken);

    /// <summary>The project's first cursor, below which even the recovery overlap must ignore comments.</summary>
    Task<DateTimeOffset> GetProjectCutoverAsync(ProjectKey project, CancellationToken cancellationToken);

    Task<DateTimeOffset?> GetCursorAsync(ProjectKey project, CancellationToken cancellationToken);

    /// <summary>Sets the initial cursor and project cutover at startup. Later calls only move the cursor forward.</summary>
    Task AdvanceCursorAsync(ProjectKey project, DateTimeOffset value, CancellationToken cancellationToken);

    /// <summary>Starts tracking, or reopens tracking when the merge request was closed before.</summary>
    Task TrackAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);

    Task<TrackedMergeRequest?> GetAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);

    /// <summary>Tracked merge requests of a project that are open or still have a checkout.</summary>
    Task<IReadOnlyList<TrackedMergeRequest>> ListAsync(ProjectKey project, CancellationToken cancellationToken);

    Task SetClosedAsync(MergeRequestKey mergeRequest, bool closed, CancellationToken cancellationToken);

    Task SetCheckoutAsync(
        MergeRequestKey mergeRequest,
        bool present,
        string? problem,
        CancellationToken cancellationToken);

    Task SetSnapshotAsync(
        MergeRequestKey mergeRequest,
        MergeRequestSnapshot snapshot,
        DateTimeOffset? gitLabUpdatedAt,
        CancellationToken cancellationToken);
}
