using CodeReviewer.Persistence;
using CodeReviewer.Publication;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Does everything that follows a scheduled review: tracking, the reaction, the progress note and waking the worker.
/// Every step can be repeated. The job is already durable, so no failure here undoes it.
/// </summary>
internal sealed class ReviewAnnouncer(
    IJobStore jobs,
    ITrackingStore tracking,
    IReviewPublisher publisher,
    JobSignal signal,
    ISecretRedactor redactor,
    ILogger<ReviewAnnouncer> logger)
{
    public async Task AnnounceAsync(ProjectContext project, Guid jobId, CancellationToken cancellationToken)
    {
        try
        {
            // A worker may already have taken the job. It reports its own progress, and an older state must not replace it.
            ReviewJob? job = await jobs.GetAsync(jobId, cancellationToken);
            if (job is null)
            {
                return;
            }

            await tracking.TrackAsync(job.MergeRequest, cancellationToken);
            if (job.State == JobState.Queued)
            {
                await PublishAsync(project, job, cancellationToken);
            }
        }
        finally
        {
            signal.Notify();
        }
    }

    private async Task PublishAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken)
    {
        await publisher.SetReactionAsync(
            project,
            job.MergeRequest,
            job.NoteId,
            StatusReaction.Received,
            cancellationToken);
        try
        {
            await publisher.PublishProgressAsync(project, job, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "{MergeRequest}: the review is scheduled, but its progress note could not be published: {Problem}",
                job.MergeRequest,
                redactor.Summarize(exception.Message));
        }
    }
}
