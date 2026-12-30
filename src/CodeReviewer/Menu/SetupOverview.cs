namespace CodeReviewer.Menu;

/// <summary>The local setup without contacting GitLab, a model or ngrok.</summary>
internal sealed record SetupOverview
{
    public required IReadOnlyList<ProjectSummary> Projects { get; init; }
    public required string? WebhookUrl { get; init; }
    public required bool HasTunnelDomain { get; init; }
    public required bool HasAuthtoken { get; init; }
    public required bool TunnelEnabled { get; init; }
    public required int ConcurrentReviews { get; init; }
    public required int ConcurrentModels { get; init; }

    /// <summary>True when another window or the Windows service already runs the reviewer.</summary>
    public required bool IsRunning { get; init; }

    public bool HasTunnel => !TunnelEnabled || (HasTunnelDomain && HasAuthtoken);

    public bool CanStart => HasTunnel && Projects.Any(project => project.IsReady);

    /// <summary>The first thing that still has to be done.</summary>
    public MenuAction NextStep => (HasTunnel, CanStart) switch
    {
        (false, _) => MenuAction.Tunnel,
        (_, false) => MenuAction.Projects,
        _ => MenuAction.Start
    };
}
