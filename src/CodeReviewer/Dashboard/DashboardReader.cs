using CodeReviewer.Hosting;
using CodeReviewer.Models;
using CodeReviewer.Persistence;
using CodeReviewer.Review;
using CodeReviewer.Terminal;
using CodeReviewer.Tunnel;

namespace CodeReviewer.Dashboard;

/// <summary>Collects what the dashboard shows. It only reads, and one screen uses it at a time.</summary>
internal sealed class DashboardReader(
    IJobStore jobs,
    IReviewStore reviews,
    OverviewStore overview,
    IProjectRegistry registry,
    ITunnelStatus tunnel,
    AgentActivity activity,
    ReviewFacts facts,
    LogBuffer log,
    LogNames names,
    ActivityFeed feed,
    ReviewerSettings settings,
    TimeProvider timeProvider)
{
    private const int MaxRecent = 3;

    private static readonly TimeSpan HistoryInterval = TimeSpan.FromSeconds(10);

    private readonly DateTimeOffset _startedAt = timeProvider.GetUtcNow();
    private readonly int _reviewerCount = settings.Models.Reviewers.DistinctBy(reviewer => reviewer.Agent).Count();
    private readonly Dictionary<Guid, TrackedReview> _tracked = [];
    private History _history = History.Empty;

    public async Task<DashboardSnapshot> ReadAsync(CancellationToken cancellationToken)
    {
        DateTimeOffset now = timeProvider.GetUtcNow();
        ReviewJob[] active =
        [
            .. (await jobs.ListActiveAsync(cancellationToken))

                // A request that is still being checked can be declined.
                .Where(job => job.State != JobState.Admitting)
                .OrderBy(job => job.State == JobState.Running ? 0 : 1)
        ];
        await ReadHistoryAsync(active, now, cancellationToken);
        IReadOnlyList<AgentActivityEntry> agents = activity.List();
        DashboardSnapshot snapshot = new()
        {
            Time = now.ToLocalTime(),
            Uptime = now - _startedAt,
            WebhookUrl = settings.Tunnel.Domain.Length == 0
                ? null
                : $"https://{TunnelDomain.Normalize(settings.Tunnel.Domain)}{settings.Webhook.Path}",
            Tunnel = tunnel.Status,
            LastWebhook = now - _history.LastWebhookAt,
            Projects = [.. settings.Projects.Where(project => project.Enabled).Select(project => CreateProject(project, now))],
            Reviews = await CreateCardsAsync(active, agents, now, cancellationToken),
            Commands = [.. agents.Where(entry => entry.JobId is null).Select(entry => CreateCommand(entry, now))],
            Recent = _history.Recent,
            Session = _history.Session,
            Log = [.. log.Read().Select(line => line with { Text = names.Rewrite(line.Text) })]
        };
        return snapshot with { Events = feed.Update(snapshot) };
    }

    /// <summary>The history changes when a review ends. Webhooks can arrive at any time, so it is also read regularly.</summary>
    private async Task ReadHistoryAsync(ReviewJob[] active, DateTimeOffset now, CancellationToken cancellationToken)
    {
        bool changed = !_history.Active.SetEquals(active.Select(job => job.Id));
        if (!changed && now - _history.ReadAt < HistoryInterval)
        {
            return;
        }

        IReadOnlyList<ReviewJob> recent = await overview.ListRecentAsync(MaxRecent, cancellationToken);
        List<FinishedReview> finished = [];
        foreach (ReviewJob job in recent)
        {
            finished.Add(_history.Recent.FirstOrDefault(known => known.JobId == job.Id)
                ?? CreateFinished(job, await reviews.GetOutcomeAsync(job.Id, cancellationToken)));
        }

        _history = new History(
            now,
            [.. active.Select(job => job.Id)],
            finished,
            (await overview.ListProjectsAsync(cancellationToken)).ToDictionary(entry => entry.Project),
            await overview.GetTotalsAsync(_startedAt, cancellationToken),
            await overview.FindLastDeliveryAsync(cancellationToken));
    }

    private async Task<IReadOnlyList<ReviewCard>> CreateCardsAsync(
        ReviewJob[] active,
        IReadOnlyList<AgentActivityEntry> agents,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        foreach (Guid ended in _tracked.Keys.Except(active.Select(job => job.Id)).ToList())
        {
            _tracked.Remove(ended);
        }

        List<ReviewCard> cards = [];
        int waiting = 0;
        foreach (ReviewJob job in active)
        {
            if (job.State == JobState.Running)
            {
                AgentActivityEntry[] own = [.. agents.Where(entry => entry.JobId == job.Id)];
                cards.Add(CreateCard(job, own, await TrackAsync(job, own, now, cancellationToken), now));
            }
            else
            {
                waiting++;
                cards.Add(CreateCard(job, ReviewText.DescribeQueue(waiting), [], now));
            }
        }

        return cards;
    }

    /// <summary>
    /// Reads saved results only while some are missing: those of agents that ended, and the build check until it ended.
    /// </summary>
    private async Task<TrackedReview> TrackAsync(
        ReviewJob job,
        AgentActivityEntry[] agents,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (!_tracked.TryGetValue(job.Id, out TrackedReview? review))
        {
            review = new TrackedReview();
            _tracked[job.Id] = review;
        }

        int ended = agents.Count(entry => entry is { Role: AgentRole.Reviewer, State: AgentActivityState.Done });
        if (job.Stage != review.Stage || ended > review.Reviewers.Count)
        {
            review.Reviewers = job.Stage < JobStage.Reviewing
                ? []
                : [.. (await reviews.ListReviewersAsync(job.Id, cancellationToken)).Select(record => record.Outcome)];
        }

        if (job.Stage >= JobStage.Reviewing)
        {
            review.Diagnostics ??= await reviews.GetDiagnosticsAsync(job.Id, cancellationToken);
        }

        review.Stage = job.Stage;
        review.Clock.Observe(job, review.Diagnostics is not null, now);
        return review;
    }

    private ReviewCard CreateCard(ReviewJob job, AgentActivityEntry[] agents, TrackedReview review, DateTimeOffset now)
    {
        ReviewSteps steps = new(
            job,
            agents,
            review.Reviewers,
            _reviewerCount,
            review.Diagnostics,
            facts.Find(job.Id) is not null,
            review.Clock,
            now);
        DateTimeOffset? retry = facts.FindRetry(job.Id);
        string? notice = job.CancelRequested
            ? "cancelling"
            : retry is { } start ? $"an attempt failed, trying again in {Widgets.Duration(start - now)}" : null;
        ReviewCard card = CreateCard(job, notice, steps.Create(), now);
        return card with { IsPaused = retry is not null };
    }

    private ReviewCard CreateCard(ReviewJob job, string? notice, IReadOnlyList<ReviewStep> steps, DateTimeOffset now) => new(
        job.Id,
        GetAlias(job.MergeRequest.Project),
        job.MergeRequest.Iid,
        facts.Find(job.Id),
        ReviewText.Describe(job),
        job.State == JobState.Running,
        IsPaused: false,
        notice,
        now - (job.StartedAt ?? job.CreatedAt),
        steps);

    private CommandLineItem CreateCommand(AgentActivityEntry entry, DateTimeOffset now) => new(
        GetAlias(entry.MergeRequest.Project),
        entry.MergeRequest.Iid,
        ReviewSteps.CreateLine(entry, null, now));

    private ProjectLine CreateProject(ProjectSettings project, DateTimeOffset now)
    {
        ProjectKey key = new(project.Instance, project.ProjectId);
        ProjectActivity? history = _history.Projects.GetValueOrDefault(key);
        return new ProjectLine(
            project.Alias,
            project.ProjectId,
            DescribeProblem(key),
            history?.Reviews ?? 0,
            now - history?.LastReviewAt);
    }

    private string? DescribeProblem(ProjectKey key)
    {
        if (!registry.TryGet(key, out ProjectContext? project))
        {
            return "its settings need attention";
        }

        if (project.IsReady)
        {
            return null;
        }

        return ReferenceEquals(project.Runtime, ProjectRuntimeState.NotActivated)
            ? "connecting"
            : project.Runtime.Problem ?? "not ready";
    }

    private FinishedReview CreateFinished(ReviewJob job, ReviewOutcome? outcome)
    {
        DateTimeOffset end = job.FinishedAt ?? timeProvider.GetUtcNow();
        return new FinishedReview(
            job.Id,
            end.ToLocalTime(),
            GetAlias(job.MergeRequest.Project),
            job.MergeRequest.Iid,
            ReviewText.DescribeKind(job),
            job.State,
            ReviewText.Describe(job, outcome, settings.Limits.MaxReplacements),
            end - (job.StartedAt ?? job.CreatedAt));
    }

    private string GetAlias(ProjectKey key) =>
        settings.Projects.Find(project => project.Instance == key.InstanceKey && project.ProjectId == key.ProjectId)?.Alias
            ?? $"project {key.ProjectId}";

    private sealed class TrackedReview
    {
        public ReviewClock Clock { get; } = new();
        public JobStage? Stage { get; set; }
        public IReadOnlyList<ReviewerOutcome> Reviewers { get; set; } = [];
        public DiagnosticsReport? Diagnostics { get; set; }
    }

    private sealed record History(
        DateTimeOffset ReadAt,
        HashSet<Guid> Active,
        IReadOnlyList<FinishedReview> Recent,
        IReadOnlyDictionary<ProjectKey, ProjectActivity> Projects,
        ReviewTotals Session,
        DateTimeOffset? LastWebhookAt)
    {
        public static History Empty { get; } =
            new(DateTimeOffset.MinValue, [], [], new Dictionary<ProjectKey, ProjectActivity>(), ReviewTotals.None, null);
    }
}
