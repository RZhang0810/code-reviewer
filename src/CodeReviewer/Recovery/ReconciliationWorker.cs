namespace CodeReviewer.Recovery;

/// <summary>Reconciles every project once it is ready and then at a fixed interval, each in its own loop.</summary>
internal sealed class ReconciliationWorker(
    IProjectRegistry registry,
    ProjectReconciler reconciler,
    ReviewerSettings settings,
    ProblemLog problems,
    TimeProvider time) : BackgroundService
{
    private const int ShortestIntervalSeconds = 10;

    private static readonly TimeSpan ReadinessCheckInterval = TimeSpan.FromSeconds(5);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(registry.Projects.Select(project => RunProjectAsync(project, stoppingToken)));

    private async Task RunProjectAsync(ProjectContext project, CancellationToken stoppingToken)
    {
        TimeSpan interval = TimeSpan.FromSeconds(
            Math.Max(ShortestIntervalSeconds, settings.Limits.ReconcileIntervalSeconds));
        while (true)
        {
            while (!project.IsReady)
            {
                await Task.Delay(ReadinessCheckInterval, time, stoppingToken);
            }

            await ReconcileAsync(project, stoppingToken);
            await Task.Delay(interval, time, stoppingToken);
        }
    }

    private async Task ReconcileAsync(ProjectContext project, CancellationToken stoppingToken)
    {
        const string Subject = "reconciliation";
        try
        {
            await reconciler.RunAsync(project, stoppingToken);
            problems.Clear(project, Subject);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            problems.Report(project, Subject, exception);
        }
    }
}
