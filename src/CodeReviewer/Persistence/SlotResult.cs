namespace CodeReviewer.Persistence;

/// <param name="Acquired">True when the returned job holds the slot for this command.</param>
/// <param name="Job">
/// The new job, the earlier job created for the same comment, or the other active job that holds the slot.
/// </param>
public sealed record SlotResult(bool Acquired, ReviewJob Job);
