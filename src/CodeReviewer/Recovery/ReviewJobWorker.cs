using CodeReviewer.Models;
using CodeReviewer.Persistence;
using CodeReviewer.Review;

namespace CodeReviewer.Recovery;

/// <summary>Runs queued and interrupted review jobs in a fixed number of independent slots.</summary>
internal sealed class ReviewJobWorker(
    IProjectRegistry registry,
    IJobStore jobs,
    ReviewJobRunner runner,
    JobSettlement settlement,
    ActiveJobs active,
    AgentActivity activity,
    ReviewFacts facts,
    JobSignal signal,
    HostIdentity host,
    ReviewerSettings settings,
    ProblemLog problems,
    TimeProvider time,
    ILogger<ReviewJobWorker> logger) : BackgroundService
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
    {
        int slots = Math.Max(1, settings.Limits.ConcurrentReviews);
        return Task.WhenAll(Enumerable.Range(0, slots).Select(_ => RunSlotAsync(stoppingToken)));
    }

    private async Task RunSlotAsync(CancellationToken stoppingToken)
    {
        // A job that waits for a retry keeps its lease but does not occupy the slot.
        List<Task> waitingRetries = [];
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                waitingRetries.RemoveAll(retry => retry.IsCompleted);
                if (!await RunNextAsync(waitingRetries, stoppingToken))
                {
                    await signal.WaitAsync(PollInterval, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                logger.LogError("Taking the next review failed: {Error}", problems.Describe(exception));
                await PauseAsync(stoppingToken);
            }
        }

        await Task.WhenAll(waitingRetries);
    }

    /// <summary>Runs one job to its end. Returns false when no job is due.</summary>
    private async Task<bool> RunNextAsync(List<Task> waitingRetries, CancellationToken stoppingToken)
    {
        ProjectKey[] ready = [.. registry.Projects.Where(project => project.IsReady).Select(project => project.Key)];
        if (ready.Length == 0)
        {
            return false;
        }

        TimeSpan duration = TimeSpan.FromSeconds(settings.Limits.JobLeaseSeconds);
        ReviewJob? job = await jobs.LeaseNextAsync(host.LeaseOwner, duration, ready, stoppingToken);
        if (job is null || !registry.TryGet(job.MergeRequest.Project, out ProjectContext? project))
        {
            return false;
        }

        // One signal can stand for several queued jobs, so let another free slot look too.
        signal.Notify();
        DateTimeOffset deadline = job.DeadlineAt
            ?? JobDeadline.From(job.CreatedAt, job.Request.Depth, settings.Limits);
        JobLease lease = new(job, deadline, jobs, host.LeaseOwner, duration, time, logger, stoppingToken);
        if (!active.TryAdd(job.Id, lease.Work))
        {
            // The PC slept past the lease while another slot was running this job. That slot owns the job again now.
            await lease.DisposeAsync();
            return true;
        }

        await RunLeasedAsync(project, lease, waitingRetries);
        return true;
    }

    private async Task RunLeasedAsync(ProjectContext project, JobLease lease, List<Task> waitingRetries)
    {
        bool waiting = false;
        try
        {
            JobDecision decision = await runner.RunAsync(project, lease);
            if (decision.Kind == JobDecisionKind.RetryLater)
            {
                logger.LogInformation(
                    "{Project} !{Iid}: trying again in {Delay:hh\\:mm\\:ss}. {Detail}",
                    project.Alias,
                    lease.Job.MergeRequest.Iid,
                    decision.Delay,
                    decision.Detail);
                facts.WaitForRetry(lease.Job.Id, decision.Delay);
                waiting = true;
                waitingRetries.Add(RetryLaterAsync(project, lease, decision));
                return;
            }

            await settlement.ApplyAsync(project, lease, decision);
        }
        finally
        {
            if (!waiting)
            {
                await ReleaseAsync(lease);
            }
        }
    }

    private async Task RetryLaterAsync(ProjectContext project, JobLease lease, JobDecision retry)
    {
        try
        {
            JobDecision decision = await runner.WaitForRetryAsync(project, lease, retry);
            await settlement.ApplyAsync(project, lease, decision);
        }
        finally
        {
            await ReleaseAsync(lease);
        }
    }

    private async Task ReleaseAsync(JobLease lease)
    {
        active.Remove(lease.Job.Id);
        activity.Forget(lease.Job.Id);
        facts.Forget(lease.Job.Id);
        await lease.DisposeAsync();
    }

    private async Task PauseAsync(CancellationToken stoppingToken)
    {
        try
        {
            await Task.Delay(PollInterval, time, stoppingToken);
        }
        catch (OperationCanceledException)
        {
            // The loop condition ends the slot.
        }
    }
}
