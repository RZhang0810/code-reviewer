using System.Collections.Concurrent;
using System.Globalization;
using CodeReviewer.Checkout;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Recovery;

/// <summary>
/// Refreshes one merge request at a time. GitLab and storage failures reach the caller, which repeats the refresh later.
/// </summary>
internal sealed class MergeRequestRefresher(
    IGitLabClientFactory clients,
    ITrackingStore tracking,
    IJobStore jobs,
    ActiveJobs activeJobs,
    IReviewPublisher publisher,
    ICheckoutManager checkouts,
    ProblemLog problems,
    TimeProvider time,
    ILogger<MergeRequestRefresher> logger) : IMergeRequestRefresher
{
    private static readonly TimeSpan FirstRemovalRetry = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LongestRemovalRetry = TimeSpan.FromDays(1);

    // One small entry per tracked merge request refreshed during this run.
    private readonly ConcurrentDictionary<MergeRequestKey, SemaphoreSlim> _gates = new();
    private readonly ConcurrentDictionary<MergeRequestKey, (DateTimeOffset NotBefore, TimeSpan Delay)> _removals = new();

    public async Task RefreshAsync(ProjectContext project, long iid, CancellationToken cancellationToken)
    {
        MergeRequestKey key = new(project.Key.InstanceKey, project.Key.ProjectId, iid);
        if (!project.IsReady || await tracking.GetAsync(key, cancellationToken) is null)
        {
            return;
        }

        SemaphoreSlim gate = _gates.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            await RefreshTrackedAsync(project, key, cancellationToken);
        }
        finally
        {
            gate.Release();
        }
    }

    public async Task RefreshForPipelineAsync(
        ProjectContext project,
        long pipelineId,
        string? commitSha,
        CancellationToken cancellationToken)
    {
        if (!project.IsReady)
        {
            return;
        }

        IReadOnlyList<TrackedMergeRequest> tracked = await tracking.ListAsync(project.Key, cancellationToken);
        TrackedMergeRequest[] open = [.. tracked.Where(item => !item.Closed)];
        if (open.Length == 0)
        {
            return;
        }

        IReadOnlyList<long> affected = FindByHead(open, commitSha);
        if (affected.Count == 0)
        {
            affected = await FindByPipelineAsync(project, open, pipelineId, cancellationToken);
        }

        foreach (long iid in affected)
        {
            await RefreshAsync(project, iid, cancellationToken);
        }
    }

    private async Task RefreshTrackedAsync(
        ProjectContext project,
        MergeRequestKey key,
        CancellationToken cancellationToken)
    {
        TrackedMergeRequest? tracked = await tracking.GetAsync(key, cancellationToken);
        if (tracked is null)
        {
            return;
        }

        GitLabMergeRequest mergeRequest = await clients.Create(project).GetMergeRequestAsync(key.Iid, cancellationToken);
        switch (mergeRequest.State)
        {
            case "opened":
                await RefreshOpenAsync(project, tracked, cancellationToken);
                break;
            case "closed":
            case "merged":
                await RefreshClosedAsync(project, tracked, mergeRequest.State, cancellationToken);
                break;
            default:
                // GitLab locks a merge request only while it merges. The next cycle sees the final state.
                break;
        }
    }

    /// <summary>
    /// A running review of an older revision is left alone on purpose. The pipeline checks the revision before it
    /// publishes, so nothing outdated appears, and a series of pushes leads to one replacement for the latest revision.
    /// Cancelling on every push would use up the allowed replacements before the author has finished.
    /// </summary>
    private async Task RefreshOpenAsync(
        ProjectContext project,
        TrackedMergeRequest tracked,
        CancellationToken cancellationToken)
    {
        if (tracked.Closed)
        {
            await tracking.TrackAsync(tracked.Key, cancellationToken);
            _removals.TryRemove(tracked.Key, out _);
            logger.LogInformation("{Project} !{Iid}: reopened and tracked again.", project.Alias, tracked.Key.Iid);
        }

        await publisher.RefreshSummaryAsync(project, tracked.Key, cancellationToken);
    }

    private async Task RefreshClosedAsync(
        ProjectContext project,
        TrackedMergeRequest tracked,
        string state,
        CancellationToken cancellationToken)
    {
        bool busy = await StopActiveJobAsync(project, tracked.Key, state, cancellationToken);
        if (!tracked.Closed)
        {
            await RefreshFinalSummaryAsync(project, tracked.Key, cancellationToken);
            await tracking.SetClosedAsync(tracked.Key, closed: true, cancellationToken);
            logger.LogInformation("{Project} !{Iid}: {State}, tracking ended.", project.Alias, tracked.Key.Iid, state);
        }

        if (tracked.CheckoutPresent && !busy)
        {
            await RemoveCheckoutAsync(tracked.Key, cancellationToken);
        }
    }

    /// <summary>Returns true while a cancelled job is still winding down and may use the checkout.</summary>
    private async Task<bool> StopActiveJobAsync(
        ProjectContext project,
        MergeRequestKey key,
        string state,
        CancellationToken cancellationToken)
    {
        if (await jobs.GetActiveAsync(key, cancellationToken) is null)
        {
            return false;
        }

        ReviewJob? job = await jobs.RequestCancelAsync(key, $"The merge request was {state}.", cancellationToken);
        if (job is null)
        {
            return false;
        }

        activeJobs.Cancel(job.Id);
        if (!job.IsActive)
        {
            // It ended in the queue, so no worker updates the reaction.
            await publisher.SetReactionAsync(project, key, job.NoteId, StatusReaction.Skipped, cancellationToken);
        }

        return job.IsActive;
    }

    /// <summary>A permanent failure, such as a deleted note, must not keep the merge request open here forever.</summary>
    private async Task RefreshFinalSummaryAsync(
        ProjectContext project,
        MergeRequestKey key,
        CancellationToken cancellationToken)
    {
        try
        {
            await publisher.RefreshSummaryAsync(project, key, cancellationToken);
        }
        catch (GitLabException exception)
            when (exception.Failure is GitLabFailure.NotFound or GitLabFailure.Forbidden or GitLabFailure.Invalid)
        {
            problems.Report(project, $"!{key.Iid} final summary", exception);
        }
    }

    /// <summary>
    /// The checkout manager logs and records each refusal. A checkout with local edits can stay for months, so the
    /// attempts become rarer instead of repeating the same message in every cycle.
    /// </summary>
    private async Task RemoveCheckoutAsync(MergeRequestKey key, CancellationToken cancellationToken)
    {
        bool refusedBefore = _removals.TryGetValue(key, out (DateTimeOffset NotBefore, TimeSpan Delay) last);
        if (refusedBefore && time.GetUtcNow() < last.NotBefore)
        {
            return;
        }

        if (await checkouts.RemoveAsync(key, cancellationToken) is null)
        {
            _removals.TryRemove(key, out _);
            return;
        }

        TimeSpan delay = refusedBefore ? last.Delay * 2 : FirstRemovalRetry;
        if (delay > LongestRemovalRetry)
        {
            delay = LongestRemovalRetry;
        }

        _removals[key] = (time.GetUtcNow() + delay, delay);
    }

    private async Task<IReadOnlyList<long>> FindByPipelineAsync(
        ProjectContext project,
        TrackedMergeRequest[] open,
        long pipelineId,
        CancellationToken cancellationToken)
    {
        GitLabPipeline pipeline;
        try
        {
            pipeline = await clients.Create(project).GetPipelineAsync(pipelineId, cancellationToken);
        }
        catch (GitLabException exception) when (exception.Failure == GitLabFailure.NotFound)
        {
            return [];
        }

        // A merged-results pipeline runs on a temporary commit, so only its ref names the merge request.
        return ParseMergeRequestRef(pipeline.Ref) is long iid
            ? [.. open.Where(item => item.Key.Iid == iid).Select(item => item.Key.Iid)]
            : FindByHead(open, pipeline.Sha);
    }

    private static IReadOnlyList<long> FindByHead(TrackedMergeRequest[] open, string? commitSha) =>
        string.IsNullOrEmpty(commitSha)
            ? []
            : [.. open.Where(item => HasHead(item, commitSha)).Select(item => item.Key.Iid)];

    private static bool HasHead(TrackedMergeRequest item, string commitSha) =>
        string.Equals(item.LastSnapshot?.Revision?.HeadSha, commitSha, StringComparison.OrdinalIgnoreCase);

    /// <summary>Reads the number from <c>refs/merge-requests/{iid}/head</c>, <c>merge</c> or <c>train</c>.</summary>
    private static long? ParseMergeRequestRef(string? reference) =>
        reference?.Split('/') is ["refs", "merge-requests", string iid, _]
        && long.TryParse(iid, NumberStyles.None, CultureInfo.InvariantCulture, out long value)
            ? value
            : null;
}
