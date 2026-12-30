using CodeReviewer.Persistence;
using CodeReviewer.Publication;
using CodeReviewer.Secrets;

namespace CodeReviewer.Recovery;

/// <summary>
/// Writes the end of an attempt. It never uses the job's own token, which is usually cancelled by then, and it never
/// throws, so a slot is always free again. When storage stays unavailable, the lease expires and the job is recovered.
/// </summary>
internal sealed class JobSettlement(
    IJobStore jobs,
    IReviewPublisher publisher,
    HostIdentity host,
    JobSignal signal,
    ReviewerSettings settings,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<JobSettlement> logger)
{
    private const int StoreAttempts = 4;

    private static readonly TimeSpan FirstStoreRetryDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan StoreTimeout = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan PublicationTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan StoppingPublicationTimeout = TimeSpan.FromSeconds(8);

    public async Task ApplyAsync(ProjectContext project, JobLease lease, JobDecision decision)
    {
        try
        {
            await lease.StopRenewingAsync();
            switch (decision.Kind)
            {
                case JobDecisionKind.Finish when decision.State is JobState state:
                    await FinishAsync(project, lease, state, decision.Detail);
                    break;
                case JobDecisionKind.Replace:
                    await ReplaceAsync(project, lease, decision.Detail ?? string.Empty);
                    break;
                case JobDecisionKind.Requeue:
                    await RequeueAsync(project, lease, decision.Detail ?? string.Empty);
                    break;
                case JobDecisionKind.Abandon:
                    LogLeaseLost(project, lease);
                    break;
            }
        }
        catch (Exception exception)
        {
            logger.LogError(
                "{Project} !{Iid}: the end of the review could not be saved. It is picked up again after its lease expires. {Error}",
                project.Alias,
                lease.Job.MergeRequest.Iid,
                redactor.Summarize(exception.ToString(), 2000));
        }
    }

    private async Task FinishAsync(ProjectContext project, JobLease lease, JobState state, string? detail)
    {
        ReviewJob job = lease.Job;
        if (!await WriteAsync(token => jobs.FinishAsync(job.Id, host.LeaseOwner, state, detail, token)))
        {
            LogLeaseLost(project, lease);
            return;
        }

        bool published = state is JobState.Completed or JobState.Partial;
        LogEnd(project, lease, state.ToString(), published ? JobStage.Finished : lease.Current.Stage, detail);
        using CancellationTokenSource timeout = CreatePublicationTimeout(lease);
        // Approval is considered only after both the publication flag and the finished job are durable.
        if (!published || project.Settings.AutoApprove)
        {
            await RefreshSummaryAsync(project, job.MergeRequest, timeout.Token);
        }

        await SetReactionAsync(project, job, GetReaction(state), timeout.Token);
    }

    private async Task ReplaceAsync(ProjectContext project, JobLease lease, string reason)
    {
        ReviewJob job = lease.Job;
        DateTimeOffset deadline = JobDeadline.From(time.GetUtcNow(), job.Request.Depth, settings.Limits);
        bool replaced = await WriteAsync(async token =>
            await jobs.SupersedeAsync(job.Id, host.LeaseOwner, reason, deadline, token) is not null);
        if (!replaced && !await IsCancelledAsync(job.Id))
        {
            LogLeaseLost(project, lease);
            return;
        }

        string result = replaced ? "Superseded, one replacement queued" : "Cancelled";
        LogEnd(project, lease, result, lease.Current.Stage, reason);
        using CancellationTokenSource timeout = CreatePublicationTimeout(lease);
        await RefreshSummaryAsync(project, job.MergeRequest, timeout.Token);
        if (replaced)
        {
            signal.Notify();
            return;
        }

        await SetReactionAsync(project, job, StatusReaction.Skipped, timeout.Token);
    }

    /// <summary>A cancel command that arrives just before the replacement wins, and no replacement is created.</summary>
    private async Task<bool> IsCancelledAsync(Guid jobId)
    {
        using CancellationTokenSource timeout = new(StoreTimeout);
        return await jobs.GetAsync(jobId, timeout.Token) is { State: JobState.Cancelled };
    }

    private async Task RequeueAsync(ProjectContext project, JobLease lease, string reason)
    {
        ReviewJob job = lease.Job;
        if (!await WriteAsync(token => jobs.RequeueAsync(job.Id, host.LeaseOwner, reason, token)))
        {
            LogLeaseLost(project, lease);
            return;
        }

        LogEnd(project, lease, "Queued again", lease.Current.Stage, reason);
        signal.Notify();
    }

    private async Task<bool> WriteAsync(Func<CancellationToken, Task<bool>> write)
    {
        using CancellationTokenSource timeout = new(StoreTimeout);
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                return await write(timeout.Token);
            }
            catch (Exception) when (attempt < StoreAttempts && !timeout.IsCancellationRequested)
            {
                await Task.Delay(FirstStoreRetryDelay * attempt, time, timeout.Token);
            }
        }
    }

    private async Task RefreshSummaryAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken)
    {
        try
        {
            await publisher.RefreshSummaryAsync(project, mergeRequest, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "{Project} !{Iid}: the summary was not updated and is refreshed later: {Error}",
                project.Alias,
                mergeRequest.Iid,
                redactor.Summarize(exception.Message));
        }
    }

    private async Task SetReactionAsync(
        ProjectContext project,
        ReviewJob job,
        StatusReaction reaction,
        CancellationToken cancellationToken)
    {
        try
        {
            await publisher.SetReactionAsync(project, job.MergeRequest, job.NoteId, reaction, cancellationToken);
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "{Project} !{Iid}: the status reaction was not updated: {Error}",
                project.Alias,
                job.MergeRequest.Iid,
                redactor.Summarize(exception.Message));
        }
    }

    private static StatusReaction GetReaction(JobState state) => state switch
    {
        JobState.Completed or JobState.Partial => StatusReaction.Done,
        JobState.Failed => StatusReaction.Failed,
        _ => StatusReaction.Skipped
    };

    private static CancellationTokenSource CreatePublicationTimeout(JobLease lease) =>
        new(lease.IsHostStopping ? StoppingPublicationTimeout : PublicationTimeout);

    private void LogEnd(ProjectContext project, JobLease lease, string result, JobStage stage, string? detail) =>
        logger.LogInformation(
            "{Project} !{Iid}: {Result} after {Duration:hh\\:mm\\:ss}, last stage {Stage}. {Detail}",
            project.Alias,
            lease.Job.MergeRequest.Iid,
            result,
            time.GetUtcNow() - lease.StartedAt,
            stage,
            detail ?? string.Empty);

    private void LogLeaseLost(ProjectContext project, JobLease lease) =>
        logger.LogWarning(
            "{Project} !{Iid}: this attempt stopped without a result because its lease was lost.",
            project.Alias,
            lease.Job.MergeRequest.Iid);
}
