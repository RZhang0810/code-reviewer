using CodeReviewer.Persistence;

namespace CodeReviewer.Recovery;

/// <summary>Runs one reconciliation cycle for one project. A failed step or merge request does not stop the others.</summary>
internal sealed class ProjectReconciler(
    ITrackingStore tracking,
    IMergeRequestRefresher refresher,
    MissedUpdateRecovery missedUpdates,
    WebhookHealthCheck webhooks,
    ProblemLog problems)
{
    private const int Concurrency = 3;

    /// <summary>Throws only for cancellation and for failures that affect every request of the project.</summary>
    public async Task RunAsync(ProjectContext project, CancellationToken cancellationToken)
    {
        await RunStepAsync(
            project,
            "missed updates",
            () => missedUpdates.RecoverAsync(project, cancellationToken),
            cancellationToken);
        await RunStepAsync(
            project,
            "summary refresh",
            () => RefreshAsync(project, cancellationToken),
            cancellationToken);
        await RunStepAsync(
            project,
            "webhook check",
            () => webhooks.RunAsync(project, cancellationToken),
            cancellationToken);
    }

    /// <summary>Refreshes every tracked merge request, because a pipeline or approval may not count as an update.</summary>
    private async Task RefreshAsync(ProjectContext project, CancellationToken cancellationToken)
    {
        IReadOnlyList<TrackedMergeRequest> tracked = await tracking.ListAsync(project.Key, cancellationToken);
        ParallelOptions options = new() { MaxDegreeOfParallelism = Concurrency, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(
            tracked.Select(item => item.Key.Iid),
            options,
            async (iid, token) => await RunStepAsync(
                project,
                $"!{iid} refresh",
                () => refresher.RefreshAsync(project, iid, token),
                token));
    }

    private async Task RunStepAsync(
        ProjectContext project,
        string subject,
        Func<Task> step,
        CancellationToken cancellationToken)
    {
        try
        {
            await step();
            problems.Clear(project, subject);
        }
        catch (Exception exception)
            when (!cancellationToken.IsCancellationRequested && !ReconcileFailure.AffectsWholeProject(exception))
        {
            problems.Report(project, subject, exception);
        }
    }
}
