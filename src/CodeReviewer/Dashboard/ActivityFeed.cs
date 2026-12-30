using CodeReviewer.Hosting;
using CodeReviewer.Models;
using CodeReviewer.Tunnel;

namespace CodeReviewer.Dashboard;

/// <summary>
/// Tells in short sentences what happened, by comparing each reading with the one before. Merges, warnings and errors
/// come from the log. Everything else stays in the full log.
/// </summary>
internal sealed class ActivityFeed(LogNames names)
{
    private const int Capacity = 100;

    private readonly List<ActivityEvent> _events = [];
    private readonly HashSet<(Guid JobId, string Step, string Agent)> _finishedAgents = [];
    private DashboardSnapshot? _previous;
    private bool _reportedReady;

    /// <summary>Takes the next reading and returns the newest events, oldest first.</summary>
    public IReadOnlyList<ActivityEvent> Update(DashboardSnapshot current)
    {
        AddConnections(current);
        AddCommands(current);
        AddReviews(current);
        AddEnded(current);
        _finishedAgents.RemoveWhere(entry => current.Reviews.All(review => review.JobId != entry.JobId));
        if (_events.Count > Capacity)
        {
            _events.RemoveRange(0, _events.Count - Capacity);
        }

        _previous = current;
        return [.. _events.Concat(ReadProblems(current.Log)).OrderBy(entry => entry.Time).TakeLast(Capacity)];
    }

    private void AddConnections(DashboardSnapshot current)
    {
        TunnelStatus? before = _previous?.Tunnel;
        if (current.Tunnel == TunnelStatus.Online && before != TunnelStatus.Online)
        {
            Add(current, ActivityKind.Good, "Tunnel connected");
        }
        else if (current.Tunnel == TunnelStatus.Starting && before == TunnelStatus.Online)
        {
            Add(current, ActivityKind.Caution, "Tunnel lost, connecting again");
        }

        if (!_reportedReady && current.Projects.Count > 0 && current.Projects.All(project => project.IsReady))
        {
            _reportedReady = true;
            Add(current, ActivityKind.Good, current.Projects.Count == 1
                ? "The project is ready"
                : $"All {current.Projects.Count} projects are ready");
        }
    }

    private void AddCommands(DashboardSnapshot current)
    {
        foreach (CommandLineItem command in current.Commands)
        {
            bool known = _previous?.Commands.Any(earlier => IsSame(earlier, command)) == true;
            if (!known)
            {
                Add(current, ActivityKind.Info, $"{command.Agent.Name} is {command.Agent.Status}", command.Project, command.Iid);
            }
        }
    }

    /// <summary>A command has no own ID, but only one of the same kind runs for a merge request at a time.</summary>
    private static bool IsSame(CommandLineItem first, CommandLineItem second) =>
        first.Project == second.Project && first.Iid == second.Iid && first.Agent.Name == second.Agent.Name;

    private void AddReviews(DashboardSnapshot current)
    {
        foreach (ReviewCard review in current.Reviews)
        {
            ReviewCard? before = _previous?.Reviews.FirstOrDefault(earlier => earlier.JobId == review.JobId);
            if (before?.IsRunning != review.IsRunning)
            {
                (ActivityKind kind, string text) = (review.IsRunning, IsKnown: before is not null) switch
                {
                    (true, _) => (ActivityKind.Info, $"Review started, {review.Description}"),
                    (false, true) => (ActivityKind.Queued, "Back in the queue"),
                    _ => (ActivityKind.Queued, "Added to the queue")
                };
                Add(current, kind, text, review.Project, review.Iid);
            }

            foreach (ReviewStep step in review.Steps)
            {
                foreach (AgentLine agent in step.Agents)
                {
                    AddAgent(current, review, step, agent, isKnownReview: before is not null);
                }
            }
        }
    }

    /// <summary>Agents that ended before the review was seen for the first time are not news.</summary>
    private void AddAgent(DashboardSnapshot current, ReviewCard review, ReviewStep step, AgentLine agent, bool isKnownReview)
    {
        (Guid JobId, string Step, string Agent) key = (review.JobId, step.Name, agent.Name);
        if (agent.State is AgentActivityState.Waiting or AgentActivityState.Working)
        {
            _finishedAgents.Remove(key);
        }
        else if (_finishedAgents.Add(key) && isKnownReview)
        {
            (ActivityKind kind, string text) = agent.State == AgentActivityState.Failed
                ? (ActivityKind.Bad, $"{agent.Name} failed: {agent.Status}")
                : (ActivityKind.Good, step.Name == ReviewSteps.Verify
                    ? agent.IsSecondOpinion ? $"{agent.Name} gave a second opinion" : $"{agent.Name} finished verifying"
                    : $"{agent.Name} finished, {agent.Status}");
            Add(current, kind, text, review.Project, review.Iid);
        }
    }

    private void AddEnded(DashboardSnapshot current)
    {
        if (_previous is null)
        {
            return;
        }

        foreach (ReviewCard ended in _previous.Reviews.Where(earlier => current.Reviews.All(now => now.JobId != earlier.JobId)))
        {
            if (current.Recent.FirstOrDefault(review => review.JobId == ended.JobId) is { } result)
            {
                string text = result.State == JobState.Completed ? $"Review completed, {result.Result}" : $"Review {result.Result}";
                Add(current, GetKind(result.State), text, result.Project, result.Iid);
            }
            else if (current.Reviews.Any(review => review.Project == ended.Project && review.Iid == ended.Iid))
            {
                Add(current, ActivityKind.Caution, "Restarted, the merge request changed", ended.Project, ended.Iid);
            }
        }
    }

    private static ActivityKind GetKind(JobState state) => state switch
    {
        JobState.Completed => ActivityKind.Good,
        JobState.Failed => ActivityKind.Bad,
        _ => ActivityKind.Caution
    };

    /// <summary>The failure of an agent is left out, because its result is already an event.</summary>
    private IEnumerable<ActivityEvent> ReadProblems(IReadOnlyList<LogLine> log) => log
        .Where(line => line.Event == LogEvents.Merged || line.Event == LogEvents.MergeStatus
            || (line.Level >= LogLevel.Warning && line.Event != LogEvents.AgentTurnFailed))
        .Select(line =>
        {
            (string? project, long? iid, string text) = names.Split(line.Text);
            ActivityKind kind = line.Event == LogEvents.Merged
                ? ActivityKind.Good
                : line.Level <= LogLevel.Warning ? ActivityKind.Caution : ActivityKind.Bad;
            return new ActivityEvent(line.Time, kind, project, iid, text);
        });

    private void Add(DashboardSnapshot current, ActivityKind kind, string text, string? project = null, long? iid = null) =>
        _events.Add(new ActivityEvent(current.Time, kind, project, iid, text));
}
