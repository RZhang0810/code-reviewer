using CodeReviewer.Publication;
using CodeReviewer.Recovery;

namespace CodeReviewer.Merging;

/// <summary>
/// Handles approved merge requests one after another, apart from reviews and commands. Nothing is lost when it stops,
/// because the regular refresh reports every approved merge request again.
/// </summary>
internal sealed class MergeWorker(
    MergeQueue queue,
    MergeCoordinator coordinator,
    IMergeRequestRefresher refresher,
    IProjectRegistry registry,
    ProblemLog problems) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                MergeRequestKey key = await queue.TakeAsync(stoppingToken);
                if (registry.TryGet(key.Project, out ProjectContext? project) && project.IsReady)
                {
                    await ProcessAsync(project, key, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
        }
    }

    private async Task ProcessAsync(ProjectContext project, MergeRequestKey key, CancellationToken stoppingToken)
    {
        string subject = $"!{key.Iid} merge";
        try
        {
            if (await coordinator.ProcessAsync(project, key, stoppingToken))
            {
                // Ends the tracking and removes the checkout at once instead of with the next cycle.
                await refresher.RefreshAsync(project, key.Iid, stoppingToken);
            }

            problems.Clear(project, subject);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            problems.Report(project, subject, exception);
        }
    }
}
