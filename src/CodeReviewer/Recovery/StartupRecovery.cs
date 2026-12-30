using System.Diagnostics;
using CodeReviewer.Persistence;

namespace CodeReviewer.Recovery;

/// <summary>
/// Restores a consistent state before any other hosted service starts, so no webhook, worker or tunnel can run into
/// leftovers of an earlier process. The database is already initialized at this point.
/// </summary>
internal sealed class StartupRecovery(
    ITrackingStore tracking,
    IJobStore jobs,
    IProjectRegistry registry,
    ReviewerSettings settings,
    TimeProvider time,
    AppPaths paths,
    ILogger<StartupRecovery> logger) : IHostedLifecycleService
{
    public async Task StartingAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = time.GetUtcNow();
        DateTimeOffset cutover = await tracking.GetOrCreateCutoverAsync(cancellationToken);
        logger.LogInformation("Comments from before {Cutover:u} are ignored.", cutover);
        foreach (ProjectContext project in registry.Projects)
        {
            if (await tracking.GetCursorAsync(project.Key, cancellationToken) is null)
            {
                await tracking.AdvanceCursorAsync(project.Key, now > cutover ? now : cutover, cancellationToken);
            }
        }

        DateTimeOffset processStart = GetProcessStart();
        int released = await jobs.ReleaseStaleAdmissionsAsync(processStart, cancellationToken);
        IReadOnlyList<ReviewJob> unfinished = await jobs.ListActiveAsync(cancellationToken);
        foreach (ReviewJob job in unfinished)
        {
            if (job.State is JobState.Queued or JobState.Running)
            {
                DateTimeOffset deadline = JobDeadline.From(now, job.Request.Depth, settings.Limits);
                await jobs.ExtendDeadlineAsync(job.Id, deadline, cancellationToken);
            }
        }

        if (released > 0 || unfinished.Count > 0)
        {
            logger.LogInformation(
                "{Unfinished} unfinished reviews continue and {Released} interrupted requests are handled again.",
                unfinished.Count,
                released);
        }

        DeleteTemporaryFiles(processStart, cancellationToken);
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StartedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static DateTimeOffset GetProcessStart()
    {
        using Process process = Process.GetCurrentProcess();
        return process.StartTime;
    }

    /// <summary>A job owns its temporary files, so whatever is older than this process was abandoned.</summary>
    private void DeleteTemporaryFiles(DateTimeOffset processStart, CancellationToken cancellationToken)
    {
        DirectoryInfo root = new(paths.TemporaryDirectory);
        if (!root.Exists)
        {
            return;
        }

        int deleted = 0;
        foreach (FileSystemInfo entry in root.EnumerateFileSystemInfos("*", OwnedFiles.DirectChildren))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (OwnedFiles.IsOlderThan(entry, processStart))
                {
                    OwnedFiles.Delete(entry);
                    deleted++;
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                logger.LogWarning(
                    "The leftover {Entry} in the temporary directory could not be deleted ({Error}).",
                    entry.Name,
                    exception.GetType().Name);
            }
        }

        if (deleted > 0)
        {
            logger.LogInformation("Deleted {Count} leftovers of interrupted work.", deleted);
        }
    }
}
