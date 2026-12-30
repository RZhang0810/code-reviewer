using CodeReviewer.GitLab;
using CodeReviewer.Secrets;

namespace CodeReviewer.Recovery;

/// <summary>Activates every project independently, so one unreachable project never delays the others.</summary>
internal sealed class ProjectActivationWorker(
    IProjectRegistry registry,
    IProjectActivator activator,
    JobSignal jobSignal,
    InboxSignal inboxSignal,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<ProjectActivationWorker> logger) : BackgroundService
{
    private static readonly TimeSpan FirstRetryDelay = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan LongestRetryDelay = TimeSpan.FromMinutes(5);

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(registry.Projects.Select(project => ActivateAsync(project, stoppingToken)));

    private async Task ActivateAsync(ProjectContext project, CancellationToken stoppingToken)
    {
        string? reported = null;
        TimeSpan delay = FirstRetryDelay;
        while (true)
        {
            ProjectRuntimeState state = await TryActivateAsync(project, stoppingToken);
            if (state.IsReady)
            {
                logger.LogInformation("{Project}: ready as @{Bot}.", project.Alias, state.Bot?.Username);
                jobSignal.Notify();
                inboxSignal.Notify();
                return;
            }

            if (!state.Retryable)
            {
                logger.LogError(
                    "{Project}: disabled until the problem is fixed and the service is restarted. {Problem}",
                    project.Alias,
                    state.Problem);
                return;
            }

            if (!string.Equals(reported, state.Problem, StringComparison.Ordinal))
            {
                logger.LogWarning("{Project}: not ready, trying again. {Problem}", project.Alias, state.Problem);
                reported = state.Problem;
            }

            await Task.Delay(delay, time, stoppingToken);
            delay = delay * 2 < LongestRetryDelay ? delay * 2 : LongestRetryDelay;
        }
    }

    private async Task<ProjectRuntimeState> TryActivateAsync(ProjectContext project, CancellationToken stoppingToken)
    {
        try
        {
            return await activator.ActivateAsync(project, stoppingToken);
        }
        catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
        {
            string problem = redactor.Summarize($"{exception.GetType().Name}: {exception.Message}");
            return new ProjectRuntimeState(IsReady: false, problem, Retryable: true, Bot: null, PathWithNamespace: null);
        }
    }
}
