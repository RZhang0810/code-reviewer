namespace CodeReviewer.Publication;

/// <summary>
/// The only component that writes to GitLab. It saves an intent before each write, finds an earlier result by hidden
/// marker and bot author after an unclear response, and never edits a note it does not own.
/// </summary>
public interface IReviewPublisher
{
    /// <summary>Posts one reply per note and purpose. Repeating the call does not post again.</summary>
    Task ReplyAsync(ProjectContext project, CommandReply reply, CancellationToken cancellationToken);

    /// <summary>Best effort. A failure is logged and never thrown, except for cancellation.</summary>
    Task SetReactionAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        long noteId,
        StatusReaction reaction,
        CancellationToken cancellationToken);

    /// <summary>
    /// Creates or edits the bot's single Code Review note to show progress. The last full-review result stays visible.
    /// </summary>
    Task PublishProgressAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken);

    /// <summary>
    /// Publishes confirmed findings, reusing earlier discussions, and returns them with their GitLab IDs. Checks the
    /// revision before it starts and on a rejected position. Throws <see cref="Review.ReviewSupersededException"/> when it changed.
    /// </summary>
    Task<IReadOnlyList<Finding>> PublishFindingsAsync(
        ProjectContext project,
        ReviewJob job,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken);

    /// <summary>Reports recheck results in the existing discussions. Resolves a fixed bot-owned thread only when the project allows it.</summary>
    Task PublishRechecksAsync(
        ProjectContext project,
        ReviewJob job,
        IReadOnlyList<RecheckResult> results,
        CancellationToken cancellationToken);

    /// <summary>
    /// Rebuilds the Code Review note from saved outcomes and current GitLab data without running a model, and updates it
    /// only when the text changed. Does nothing when this reviewer has no summary for the merge request.
    /// </summary>
    Task RefreshSummaryAsync(ProjectContext project, MergeRequestKey mergeRequest, CancellationToken cancellationToken);

    /// <summary>
    /// Publishes the final result of a job. The outcome must already be saved. Verifies the revision first and throws
    /// <see cref="Review.ReviewSupersededException"/> when it changed.
    /// </summary>
    Task PublishOutcomeAsync(
        ProjectContext project,
        ReviewJob job,
        ReviewOutcome outcome,
        CancellationToken cancellationToken);
}
