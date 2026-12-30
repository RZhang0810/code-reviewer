using CodeReviewer.GitLab;
using CodeReviewer.Persistence;
using CodeReviewer.Review;
using CodeReviewer.Secrets;

namespace CodeReviewer.Recovery;

/// <summary>Runs one attempt of a leased job and decides how it ends. It changes nothing in storage itself.</summary>
internal sealed class ReviewJobRunner(
    IReviewPipeline pipeline,
    IJobStore jobs,
    ReviewerSettings settings,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<ReviewJobRunner> logger)
{
    private const string CancelledText = "The review was cancelled.";
    private const string DeadlineText = "The review did not finish within its time limit.";
    private const string InterruptedText = "The host stopped during the review. The review continues after the restart.";
    private const string UnexpectedText = "The review stopped after an internal error. Details are in the local log.";
    private const string GitLabUnavailableText = "GitLab was temporarily unavailable.";

    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LongestRetryDelay = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan ReadTimeout = TimeSpan.FromSeconds(10);

    public async Task<JobDecision> RunAsync(ProjectContext project, JobLease lease)
    {
        ReviewJob job = lease.Job;
        if (FindReasonNotToStart(lease) is JobDecision decision)
        {
            return decision;
        }

        logger.LogInformation(
            "{Project} !{Iid}: {Depth} {Scope} review started at stage {Stage}, attempt {Attempt} of {MaxAttempts}.",
            project.Alias,
            job.MergeRequest.Iid,
            job.Request.Depth,
            job.Request.Scope.Kind,
            job.Stage,
            job.Attempt,
            settings.Limits.MaxJobAttempts);
        try
        {
            ReviewOutcome outcome = await pipeline.RunAsync(project, job, lease.Token);
            return JobDecision.Finish(outcome.State, null);
        }
        catch (Exception exception)
        {
            return await DecideAsync(project, lease, exception);
        }
    }

    /// <summary>
    /// Waits out a retry delay while the lease stays renewed. The job is neither taken by another slot nor charged with
    /// another attempt meanwhile, and a cancel command or host shutdown still takes effect at once.
    /// </summary>
    public async Task<JobDecision> WaitForRetryAsync(ProjectContext project, JobLease lease, JobDecision retry)
    {
        try
        {
            await Task.Delay(retry.Delay, time, lease.Token);
            return JobDecision.Requeue(retry.Detail ?? UnexpectedText);
        }
        catch (OperationCanceledException exception)
        {
            return await DecideAsync(project, lease, exception);
        }
    }

    private JobDecision? FindReasonNotToStart(JobLease lease)
    {
        ReviewJob job = lease.Job;
        if (job.CancelRequested)
        {
            return JobDecision.Finish(JobState.Cancelled, job.Detail ?? CancelledText);
        }

        if (lease.IsPastDeadline)
        {
            return JobDecision.Finish(JobState.Failed, DeadlineText);
        }

        int maximum = settings.Limits.MaxJobAttempts;
        return job.Attempt > maximum
            ? JobDecision.Finish(JobState.Failed, $"The review did not finish after {maximum} attempts.")
            : null;
    }

    private async Task<JobDecision> DecideAsync(ProjectContext project, JobLease lease, Exception exception)
    {
        await ReadCurrentAsync(lease);
        ReviewJob current = lease.Current;
        if (lease.IsLost || exception is LeaseLostException)
        {
            return JobDecision.Abandon;
        }

        if (current.CancelRequested)
        {
            return JobDecision.Finish(JobState.Cancelled, current.Detail ?? CancelledText);
        }

        if (exception is ReviewSupersededException superseded)
        {
            return DecideSuperseded(lease.Job, superseded);
        }

        // Work that was told to stop can fail in many ways, so the cause of the stop decides, not the exception.
        if (lease.Token.IsCancellationRequested)
        {
            return DecideStopped(lease);
        }

        return DecideFailed(project, lease, exception);
    }

    private JobDecision DecideSuperseded(ReviewJob job, ReviewSupersededException exception)
    {
        if (!exception.MergeRequestOpen)
        {
            return JobDecision.Finish(JobState.Cancelled, "The merge request was closed or merged.");
        }

        int maximum = settings.Limits.MaxReplacements;
        return job.ReplacementOrdinal >= maximum
            ? JobDecision.Finish(
                JobState.Superseded,
                $"The merge request kept changing during the review. After {maximum} automatic restarts, a new review request is needed.")
            : JobDecision.Replace(exception.Message);
    }

    private static JobDecision DecideStopped(JobLease lease)
    {
        if (lease.IsPastDeadline)
        {
            return JobDecision.Finish(JobState.Failed, DeadlineText);
        }

        return lease.IsHostStopping
            ? JobDecision.Requeue(InterruptedText)
            : JobDecision.Finish(JobState.Cancelled, CancelledText);
    }

    private JobDecision DecideFailed(ProjectContext project, JobLease lease, Exception exception)
    {
        LogFailure(project, lease.Current, exception);
        return exception switch
        {
            ReviewFailedException { Retryable: true } => RetryOrFail(lease, exception.Message, exception.InnerException),
            ReviewFailedException => JobDecision.Finish(JobState.Failed, exception.Message),
            GitLabException { IsTransient: true } => RetryOrFail(lease, GitLabUnavailableText, exception),
            _ => JobDecision.Finish(JobState.Failed, UnexpectedText)
        };
    }

    private JobDecision RetryOrFail(JobLease lease, string detail, Exception? cause)
    {
        TimeSpan delay = GetRetryDelay(lease.Job.Attempt, (cause as GitLabException)?.RetryAfter);
        bool canRetry = lease.Job.Attempt < settings.Limits.MaxJobAttempts
            && time.GetUtcNow() + delay < lease.Deadline;
        return canRetry
            ? JobDecision.RetryLater(detail, delay)
            : JobDecision.Finish(JobState.Failed, detail);
    }

    private static TimeSpan GetRetryDelay(int attempt, TimeSpan? requested)
    {
        // 30 seconds, 2 minutes, 8 minutes, then the limit.
        TimeSpan delay = FirstRetryDelay * Math.Pow(4, Math.Clamp(attempt - 1, 0, 4));
        if (delay > LongestRetryDelay)
        {
            delay = LongestRetryDelay;
        }

        return requested > delay ? requested.Value : delay;
    }

    /// <summary>Reads the cancel flag and stage even when the work was already told to stop.</summary>
    private async Task ReadCurrentAsync(JobLease lease)
    {
        try
        {
            using CancellationTokenSource timeout = new(ReadTimeout);
            lease.Current = await jobs.GetAsync(lease.Job.Id, timeout.Token) ?? lease.Current;
        }
        catch (Exception exception)
        {
            logger.LogWarning(
                "The state of the review for {MergeRequest} could not be read ({Error}).",
                lease.Job.MergeRequest,
                exception.GetType().Name);
        }
    }

    private void LogFailure(ProjectContext project, ReviewJob job, Exception exception)
    {
        bool expected = exception is ReviewFailedException or GitLabException;
        string details = expected
            ? redactor.Summarize($"{exception.Message} {exception.InnerException?.Message}", 600)
            : redactor.Summarize(exception.ToString(), 4000);
        logger.Log(
            expected ? LogLevel.Warning : LogLevel.Error,
            "{Project} !{Iid}: review attempt {Attempt} failed at stage {Stage}: {Details}",
            project.Alias,
            job.MergeRequest.Iid,
            job.Attempt,
            job.Stage,
            details);
    }
}
