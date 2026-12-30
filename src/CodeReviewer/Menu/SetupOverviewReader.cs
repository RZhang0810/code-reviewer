using CodeReviewer.Hosting;
using CodeReviewer.Secrets;
using CodeReviewer.Tunnel;

namespace CodeReviewer.Menu;

/// <summary>Reads the settings again each time, because the menu's own commands change them.</summary>
internal sealed class SetupOverviewReader(ISettingsStore settingsStore, ISecretStore secrets, AppPaths paths)
{
    public SetupOverview Read()
    {
        ReviewerSettings settings = settingsStore.Load();
        IReadOnlyList<SettingsProblem> problems = settingsStore.Validate(settings);
        string domain = TunnelDomain.Normalize(settings.Tunnel.Domain);
        bool hasDomain = TunnelDomain.IsValid(domain);
        return new SetupOverview
        {
            Projects = [.. settings.Projects.Select(project => Describe(project, problems))],
            WebhookUrl = hasDomain ? $"https://{domain}{settings.Webhook.Path}" : null,
            HasTunnelDomain = hasDomain,
            HasAuthtoken = settings.Tunnel.AuthtokenRef.Length > 0 && secrets.Exists(settings.Tunnel.AuthtokenRef),
            TunnelEnabled = settings.Tunnel.Enabled,
            ConcurrentReviews = settings.Limits.ConcurrentReviews,
            ConcurrentModels = settings.Limits.ConcurrentModelProcesses,
            IsRunning = HostLock.IsHeld(paths)
        };
    }

    private ProjectSummary Describe(ProjectSettings project, IReadOnlyList<SettingsProblem> problems)
    {
        ProjectKey key = new(project.Instance, project.ProjectId);
        string? problem = problems.Any(item => item.Project == key)
            ? "needs attention"
            : !secrets.Exists(project.AccessTokenRef) || !secrets.Exists(project.SigningTokenRef)
                ? "token missing"
                : null;
        return new ProjectSummary(project.Alias, project.ProjectId, project.Enabled, problem);
    }
}
