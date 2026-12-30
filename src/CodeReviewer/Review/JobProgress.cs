using CodeReviewer.GitLab;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Review;

/// <summary>Saves the stage of a job, shows it on the merge request and stops work when the lease was lost.</summary>
internal sealed class JobProgress(
    IJobStore jobs,
    IReviewPublisher publisher,
    TimeProvider time,
    ILogger<JobProgress> logger)
{
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Runs work while the status line on the merge request keeps changing. The updates have ended when this returns,
    /// so none can follow the final summary.
    /// </summary>
    public async Task<T> RunWithUpdatesAsync<T>(
        ProjectContext project,
        ReviewJob job,
        Func<Task<T>> work,
        CancellationToken cancellationToken)
    {
        using CancellationTokenSource finished = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task updates = UpdateAsync(project, job.Id, finished.Token);
        try
        {
            return await work();
        }
        finally
        {
            await finished.CancelAsync();
            await updates;
        }
    }

    private async Task UpdateAsync(ProjectContext project, Guid jobId, CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(UpdateInterval, time, cancellationToken);
                if (await jobs.GetAsync(jobId, cancellationToken) is { State: JobState.Running } current)
                {
                    await publisher.PublishProgressAsync(project, current, cancellationToken);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                // The next update repeats the attempt, and the final summary does not depend on it.
                logger.LogDebug(exception, "A status update of job {JobId} failed.", jobId);
            }
        }
    }

    /// <summary>Moves to a stage. A resumed job keeps a later saved stage while it repeats earlier steps.</summary>
    public async Task EnterAsync(
        ProjectContext project,
        ReviewJob job,
        string owner,
        JobStage stage,
        CancellationToken cancellationToken)
    {
        JobStage effective = job.Stage > stage ? job.Stage : stage;
        await ConfirmLeaseAsync(job, owner, effective, cancellationToken);
        logger.LogInformation("{Project} !{Iid}: stage {Stage}.", project.Alias, job.MergeRequest.Iid, stage);
        try
        {
            await publisher.PublishProgressAsync(project, job with { Stage = effective }, cancellationToken);
        }
        catch (GitLabException exception)
        {
            // The final summary matters. A missed progress update does not.
            logger.LogWarning(
                "{Project} !{Iid}: progress was not published: {Reason}",
                project.Alias,
                job.MergeRequest.Iid,
                exception.Message);
        }
    }

    /// <summary>Throws <see cref="LeaseLostException"/> when another worker owns the job.</summary>
    public async Task ConfirmLeaseAsync(ReviewJob job, string owner, JobStage stage, CancellationToken cancellationToken)
    {
        if (!await jobs.SetStageAsync(job.Id, owner, stage, cancellationToken))
        {
            throw new LeaseLostException(job.Id);
        }
    }
}
