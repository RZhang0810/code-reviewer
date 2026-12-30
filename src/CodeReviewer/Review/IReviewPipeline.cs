namespace CodeReviewer.Review;

/// <summary>Runs a leased job through preparation, review, verification and publication.</summary>
public interface IReviewPipeline
{
    /// <summary>
    /// Runs or resumes the job from its saved stage and returns the published outcome. The caller renews the lease and
    /// finishes the job. Throws <see cref="ReviewSupersededException"/>, <see cref="ReviewFailedException"/>,
    /// <see cref="LeaseLostException"/> or <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<ReviewOutcome> RunAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken);
}
