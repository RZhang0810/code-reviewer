using System.Collections.Concurrent;
using CodeReviewer.GitLab;
using CodeReviewer.Persistence;
using CodeReviewer.Recovery;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Processes stored events off the HTTP request path. A question can run alongside later commands on the same
/// merge request once its intent is known.
/// </summary>
internal sealed class InboxWorker(
    IInboxStore inbox,
    IProjectRegistry projects,
    ICommandProcessor commands,
    IMergeRequestRefresher refresher,
    InboxSignal signal,
    HostIdentity host,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<InboxWorker> logger) : BackgroundService
{
    private const int MaxParallelEntries = 16;
    internal const int MaxParallelQuestions = MaxParallelEntries - 1;
    private const int MaxCommandFailures = 20;

    /// <summary>Lower than for commands, because reconciliation reads the same data again anyway.</summary>
    private const int MaxRefreshFailures = 5;

    private static readonly TimeSpan Lease = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan RenewInterval = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LongestRetryDelay = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan ActivationRetryDelay = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan MissingProjectDelay = TimeSpan.FromMinutes(10);

    /// <summary>
    /// Failures of an entry in this process run. The stored attempt count is not used, because it also grows while a
    /// project is unavailable, and such waiting must never use up a command's retries.
    /// </summary>
    private readonly ConcurrentDictionary<long, int> _failures = new();
    private readonly ConcurrentDictionary<long, byte> _active = new();

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        List<Task> running = [];
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                running.RemoveAll(task => task.IsCompleted);
                InboxEntry? entry = running.Count < MaxParallelEntries
                    ? await TryLeaseAsync(running.Count < MaxParallelQuestions, stoppingToken)
                    : null;
                if (entry is null)
                {
                    await signal.WaitAsync(PollInterval, stoppingToken);
                    continue;
                }

                if (!_active.TryAdd(entry.Id, 0))
                {
                    // After sleep, reclaiming an expired lease restores ownership to the existing handler.
                    continue;
                }

                running.Add(Task.Run(() => HandleAsync(entry, stoppingToken), CancellationToken.None));
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The host is stopping. Running entries see the same token and return their entries below.
        }

        await Task.WhenAll(running);
    }

    private async Task<InboxEntry?> TryLeaseAsync(bool includeQuestions, CancellationToken stoppingToken)
    {
        try
        {
            return await inbox.LeaseNextAsync(host.LeaseOwner, Lease, includeQuestions, stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            logger.LogError("The inbox could not be read: {Problem}", redactor.Summarize(exception.Message));
            return null;
        }
    }

    private async Task HandleAsync(InboxEntry entry, CancellationToken stoppingToken)
    {
        using CancellationTokenSource work = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        using CancellationTokenSource finished = new();
        Task renewal = KeepLeaseAsync(entry, work, finished.Token);
        try
        {
            await ProcessAsync(entry, work, stoppingToken);
        }
        catch (Exception exception)
        {
            // Only storing the outcome can fail here. The lease then expires and the entry is processed again.
            logger.LogError(
                "Inbox entry {EntryId}: the result could not be stored: {Problem}",
                entry.Id,
                redactor.Summarize(exception.Message));
        }
        finally
        {
            try
            {
                await finished.CancelAsync();
                await renewal;
            }
            finally
            {
                _active.TryRemove(entry.Id, out _);

                // A waiting entry of the same merge request may be due now, and a processing slot is free.
                signal.Notify();
            }
        }
    }

    private async Task ProcessAsync(InboxEntry entry, CancellationTokenSource work, CancellationToken stoppingToken)
    {
        if (!projects.TryGet(entry.Data.Project, out ProjectContext? project))
        {
            await WaitForProjectAsync(
                entry,
                MissingProjectDelay,
                "the project is not configured or its settings are not valid");
            return;
        }

        if (!project.IsReady)
        {
            TimeSpan delay = project.Runtime.Retryable ? ActivationRetryDelay : MissingProjectDelay;
            await WaitForProjectAsync(entry, delay, "the project is not ready");
            return;
        }

        long started = time.GetTimestamp();
        string? result;
        try
        {
            result = await RunAsync(project, entry, work.Token);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            await DeferAsync(entry, TimeSpan.Zero, "The host stopped.");
            return;
        }
        catch (OperationCanceledException) when (work.IsCancellationRequested)
        {
            logger.LogWarning("Inbox entry {EntryId} lost its lease and was stopped.", entry.Id);
            return;
        }
        catch (Exception exception)
        {
            await RetryOrGiveUpAsync(project, entry, exception);
            return;
        }

        if (result is null)
        {
            await DeferAsync(entry, PollInterval, "The question could not start yet.");
            return;
        }

        // Not cancellable: the work is done, and losing the result would repeat it.
        await inbox.CompleteAsync(entry.Id, host.LeaseOwner, result, CancellationToken.None);
        _failures.TryRemove(entry.Id, out _);
        LogResult(project, entry, result, time.GetElapsedTime(started));
    }

    private async Task<string?> RunAsync(ProjectContext project, InboxEntry entry, CancellationToken cancellationToken)
    {
        if (entry.Data.Kind == InboxKind.Command)
        {
            return await commands.ProcessAsync(project, entry, cancellationToken);
        }

        if (entry.Data.MergeRequestIid is long iid)
        {
            await refresher.RefreshAsync(project, iid, cancellationToken);
            return "Refreshed.";
        }

        if (entry.Data.PipelineId is long pipelineId)
        {
            await refresher.RefreshForPipelineAsync(project, pipelineId, entry.Data.CommitSha, cancellationToken);
            return "Refreshed the merge requests of the pipeline.";
        }

        return "Ignored: the event names no merge request or pipeline.";
    }

    /// <summary>Keeps the entry while its project is unavailable. Project activation reports the problem itself.</summary>
    private async Task WaitForProjectAsync(InboxEntry entry, TimeSpan delay, string reason)
    {
        LogLevel level = entry.Attempts <= 1 ? LogLevel.Warning : LogLevel.Debug;
        logger.Log(
            level,
            "{Project}: inbox entry {EntryId} waits because {Reason}.",
            entry.Data.Project,
            entry.Id,
            reason);
        await DeferAsync(entry, delay, reason);
    }

    private async Task RetryOrGiveUpAsync(ProjectContext project, InboxEntry entry, Exception exception)
    {
        int failures = _failures.AddOrUpdate(entry.Id, 1, (_, count) => count + 1);
        int limit = entry.Data.Kind == InboxKind.Command ? MaxCommandFailures : MaxRefreshFailures;
        string problem = redactor.Summarize($"{exception.GetType().Name}: {exception.Message}");
        if (failures >= limit)
        {
            logger.LogError(
                "{Project} !{Iid}: {Kind} entry {EntryId} (note {NoteId}) was given up after {Failures} failures: {Problem}",
                project.Alias,
                entry.Data.MergeRequestIid,
                entry.Data.Kind,
                entry.Id,
                entry.Data.NoteId,
                failures,
                problem);
            await inbox.FailAsync(entry.Id, host.LeaseOwner, problem, CancellationToken.None);
            _failures.TryRemove(entry.Id, out _);
            return;
        }

        TimeSpan delay = GetRetryDelay(failures, exception);
        logger.LogWarning(
            "{Project} !{Iid}: {Kind} entry {EntryId} failed and is tried again in {Delay}: {Problem}",
            project.Alias,
            entry.Data.MergeRequestIid,
            entry.Data.Kind,
            entry.Id,
            delay,
            problem);
        await DeferAsync(entry, delay, problem);
    }

    /// <summary>Doubles the delay up to a limit, but never tries before GitLab allows it.</summary>
    private static TimeSpan GetRetryDelay(int failures, Exception exception)
    {
        double factor = Math.Pow(2, Math.Min(failures - 1, 10));
        TimeSpan delay = FirstRetryDelay * factor;
        delay = delay < LongestRetryDelay ? delay : LongestRetryDelay;
        return exception is GitLabException { RetryAfter: TimeSpan wait } && wait > delay ? wait : delay;
    }

    /// <summary>Not cancellable, so a stopping host returns the entry at once instead of leaving it leased.</summary>
    private Task DeferAsync(InboxEntry entry, TimeSpan delay, string reason) =>
        inbox.DeferAsync(entry.Id, host.LeaseOwner, time.GetUtcNow() + delay, reason, CancellationToken.None);

    /// <summary>
    /// Extends the lease until the entry is finished. When renewal keeps failing for a whole lease, another worker may
    /// own the entry, so the work is stopped.
    /// </summary>
    private async Task KeepLeaseAsync(InboxEntry entry, CancellationTokenSource work, CancellationToken finished)
    {
        long renewed = time.GetTimestamp();
        using PeriodicTimer timer = new(RenewInterval, time);
        try
        {
            while (await timer.WaitForNextTickAsync(finished))
            {
                if (await TryRenewAsync(entry, finished))
                {
                    renewed = time.GetTimestamp();
                }
                else if (time.GetElapsedTime(renewed) >= Lease)
                {
                    await work.CancelAsync();
                    return;
                }
            }
        }
        catch (OperationCanceledException) when (finished.IsCancellationRequested)
        {
            // The entry is finished.
        }
    }

    private async Task<bool> TryRenewAsync(InboxEntry entry, CancellationToken finished)
    {
        try
        {
            await inbox.RenewAsync(entry.Id, host.LeaseOwner, Lease, finished);
            return true;
        }
        catch (Exception exception) when (!finished.IsCancellationRequested)
        {
            logger.LogWarning(
                "Inbox entry {EntryId}: the lease could not be renewed: {Problem}",
                entry.Id,
                redactor.Summarize(exception.Message));
            return false;
        }
    }

    private void LogResult(ProjectContext project, InboxEntry entry, string result, TimeSpan duration)
    {
        // Refreshes and ordinary conversation are frequent, so they stay out of the normal console output.
        bool isRoutine = entry.Data.Kind == InboxKind.Refresh
            || result == CommandProcessor.NotAddressed;
        logger.Log(
            isRoutine ? LogLevel.Debug : LogLevel.Information,
            "{Project} !{Iid}: {Kind} finished in {Duration:0.0} s. {Result}",
            project.Alias,
            entry.Data.MergeRequestIid,
            entry.Data.Kind,
            duration.TotalSeconds,
            result);
    }
}
