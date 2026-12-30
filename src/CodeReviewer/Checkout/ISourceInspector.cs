namespace CodeReviewer.Checkout;

/// <summary>Reads pinned source and history through Git without running anything from the repository.</summary>
public interface ISourceInspector
{
    /// <summary>Compares two commits that the checkout already has. Renames are detected.</summary>
    Task<ChangeSet> CompareAsync(ICheckoutLease lease, string fromSha, string toSha, CancellationToken cancellationToken);

    /// <summary>
    /// Writes a unified patch with context to a file, limited to the given paths when any are given. Content is redacted
    /// without changing line counts. Returns the paths with missing patch content due to redaction timeouts.
    /// </summary>
    Task<IReadOnlySet<string>> WritePatchAsync(
        ICheckoutLease lease,
        string fromSha,
        string toSha,
        IReadOnlyCollection<string> paths,
        string destinationFile,
        CancellationToken cancellationToken);

    /// <summary>
    /// Confirms that <paramref name="ancestorSha"/> is an ancestor of the pinned head, fetching it from the project when
    /// it is missing. Returns false when that cannot be established.
    /// </summary>
    Task<bool> IsAncestorAsync(
        ProjectContext project,
        ICheckoutLease lease,
        string ancestorSha,
        CancellationToken cancellationToken);

    /// <summary>Reads a text file at a commit, or null when it does not exist, is binary or is larger than the limit.</summary>
    Task<string?> ReadFileAsync(
        ICheckoutLease lease,
        string sha,
        string path,
        int maxBytes,
        CancellationToken cancellationToken);

    /// <summary>Lists tracked file paths at a commit.</summary>
    Task<IReadOnlyList<string>> ListFilesAsync(ICheckoutLease lease, string sha, CancellationToken cancellationToken);

    /// <summary>
    /// Exports one commit as plain files, without a <c>.git</c> directory, into a new directory owned by the caller.
    /// </summary>
    Task ExportAsync(ICheckoutLease lease, string sha, string destinationDirectory, CancellationToken cancellationToken);
}
