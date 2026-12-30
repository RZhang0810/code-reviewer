namespace CodeReviewer.Checkout;

/// <summary>
/// Keeps one pinned checkout per open merge request at a fixed path. The access token reaches Git only through the
/// child process environment, never through arguments, remotes or files.
/// </summary>
public interface ICheckoutManager
{
    /// <summary>Computes the stable paths and creates the launch directory. It does not touch the checkout.</summary>
    CheckoutLayout GetLayout(MergeRequestKey mergeRequest);

    /// <summary>
    /// Fetches the exact base, start and head commits, pins the checkout to the head and confirms it. A checkout already
    /// at this head is shared. Another head waits until earlier users finish. Throws
    /// <see cref="CheckoutConflictException"/> instead of losing local changes, and
    /// <see cref="RevisionUnavailableException"/> when the exact commits are not available.
    /// </summary>
    Task<ICheckoutLease> AcquireAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        RevisionIdentity revision,
        CancellationToken cancellationToken);

    /// <summary>
    /// Leases the checkout at whatever commit it is pinned to, for a question. Returns null when there is no usable one.
    /// The revision's base, start and target values come from the checkout's saved pin.
    /// </summary>
    Task<ICheckoutLease?> TryAcquireCurrentAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);

    /// <summary>Returns null when HEAD and every file still match the pinned commit, otherwise a short description of the difference.</summary>
    Task<string?> FindChangesAsync(ICheckoutLease lease, CancellationToken cancellationToken);

    /// <summary>
    /// Removes only the checkout once it is idle. Keeps the launch directory. Returns null on success, or why it was
    /// kept, for example because of local edits.
    /// </summary>
    Task<string?> RemoveAsync(MergeRequestKey mergeRequest, CancellationToken cancellationToken);
}
