using CodeReviewer.Hosting;
using CodeReviewer.Persistence;
using CodeReviewer.Tunnel;

namespace CodeReviewer.Dashboard;

/// <summary>Everything one frame of the dashboard shows.</summary>
internal sealed record DashboardSnapshot
{
    /// <summary>Local time of the reading.</summary>
    public required DateTimeOffset Time { get; init; }
    public required TimeSpan Uptime { get; init; }

    /// <summary>Null while no public domain is configured.</summary>
    public required string? WebhookUrl { get; init; }
    public required TunnelStatus Tunnel { get; init; }

    /// <summary>Time since GitLab last delivered an event. Null when none is known.</summary>
    public required TimeSpan? LastWebhook { get; init; }
    public required IReadOnlyList<ProjectLine> Projects { get; init; }

    /// <summary>Running reviews first, then the queue.</summary>
    public required IReadOnlyList<ReviewCard> Reviews { get; init; }
    public required IReadOnlyList<CommandLineItem> Commands { get; init; }

    /// <summary>Newest first.</summary>
    public required IReadOnlyList<FinishedReview> Recent { get; init; }

    /// <summary>What was finished since the start.</summary>
    public required ReviewTotals Session { get; init; }

    /// <summary>Oldest first.</summary>
    public required IReadOnlyList<LogLine> Log { get; init; }

    /// <summary>Oldest first.</summary>
    public IReadOnlyList<ActivityEvent> Events { get; init; } = [];

    /// <summary>True while nothing is running or waiting.</summary>
    public bool IsIdle => Reviews.Count == 0 && Commands.Count == 0;

    /// <summary>True while the picture contains a spinner.</summary>
    public bool IsMoving => Commands.Count > 0 || Reviews.Any(review => review.IsRunning) || Tunnel == TunnelStatus.Starting;
}
