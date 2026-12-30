using CodeReviewer.Persistence;

namespace CodeReviewer.Recovery;

/// <summary>Applies the retention settings once a day and frees review slots that a failed admission left behind.</summary>
internal sealed class CleanupService(
    IInboxStore inbox,
    IJobStore jobs,
    BuildBaselineStore buildBaselines,
    EvidenceCleaner evidence,
    ReviewerSettings settings,
    ProblemLog problems,
    TimeProvider time,
    ILogger<CleanupService> logger) : BackgroundService
{
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan PruneInterval = TimeSpan.FromDays(1);

    // Admission rules need a few GitLab reads, so a slot held this long has no owner any more.
    private static readonly TimeSpan LongestAdmission = TimeSpan.FromHours(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        DateTimeOffset nextPrune = time.GetUtcNow();
        while (true)
        {
            await RunStepAsync("interrupted requests", ReleaseAdmissionsAsync, stoppingToken);
            if (time.GetUtcNow() >= nextPrune)
            {
                nextPrune = time.GetUtcNow() + PruneInterval;
                await RunStepAsync("inbox entries", PruneInboxAsync, stoppingToken);
                await RunStepAsync("review jobs", PruneJobsAsync, stoppingToken);
                await RunStepAsync("build baselines", token =>
                    buildBaselines.PruneAsync(GetLimit(settings.Retention.EvidenceDays), token), stoppingToken);
                await RunStepAsync("evidence directories", PruneEvidenceAsync, stoppingToken);
            }

            await Task.Delay(CheckInterval, time, stoppingToken);
        }
    }

    private Task<int> ReleaseAdmissionsAsync(CancellationToken cancellationToken) =>
        jobs.ReleaseStaleAdmissionsAsync(time.GetUtcNow() - LongestAdmission, cancellationToken);

    private Task<int> PruneInboxAsync(CancellationToken cancellationToken) =>
        inbox.PruneAsync(GetLimit(settings.Retention.InboxDays), cancellationToken);

    private Task<int> PruneJobsAsync(CancellationToken cancellationToken) =>
        jobs.PruneAsync(GetLimit(settings.Retention.JobDays), cancellationToken);

    private Task<int> PruneEvidenceAsync(CancellationToken cancellationToken) =>
        Task.Run(() => evidence.Prune(GetLimit(settings.Retention.EvidenceDays), cancellationToken), cancellationToken);

    /// <summary>Keeps at least one day, so a wrong setting cannot delete the records of running work.</summary>
    private DateTimeOffset GetLimit(int days) => time.GetUtcNow().AddDays(-Math.Max(1, days));

    private async Task RunStepAsync(
        string subject,
        Func<CancellationToken, Task<int>> step,
        CancellationToken stoppingToken)
    {
        try
        {
            int count = await step(stoppingToken);
            if (count > 0)
            {
                logger.LogInformation("Cleanup removed {Count} old {Subject}.", count, subject);
            }
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogWarning("Cleanup of {Subject} failed: {Error}", subject, problems.Describe(exception));
        }
    }
}
