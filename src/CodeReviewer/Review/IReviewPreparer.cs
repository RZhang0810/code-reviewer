namespace CodeReviewer.Review;

/// <summary>Captures the revision, pins the checkout, settles the effective scope and builds the evidence.</summary>
public interface IReviewPreparer
{
    /// <summary>
    /// Prepares a leased job, or repeats the preparation for its saved revision after a restart. Throws
    /// <see cref="ReviewSupersededException"/> when the merge request changed or closed, and
    /// <see cref="ReviewFailedException"/> when the review cannot be prepared.
    /// </summary>
    Task<PreparedReview> PrepareAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken);
}
