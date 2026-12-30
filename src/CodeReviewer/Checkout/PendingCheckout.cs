namespace CodeReviewer.Checkout;

/// <summary>
/// Marks a checkout operation that has not finished. After a crash or cancellation it tells our own half-written files
/// apart from local edits: only content of a known commit may be replaced.
/// </summary>
/// <param name="KnownCommits">Commits whose files may be on disk. Empty while the repository is first created.</param>
internal sealed record PendingCheckout(IReadOnlyList<string> KnownCommits, DateTimeOffset StartedAt);
