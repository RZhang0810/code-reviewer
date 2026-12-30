using CodeReviewer.Models;
using CodeReviewer.Terminal;

namespace CodeReviewer.Dashboard;

/// <summary>Turns the state of a running review into the steps that the overview shows.</summary>
/// <param name="agents">Agents of this review, in the order in which they appeared.</param>
/// <param name="reviewers">Saved results. They include reviewers that finished before a restart.</param>
/// <param name="reviewerCount">How many reviewers every review uses.</param>
/// <param name="diagnostics">Null until the build check ended.</param>
/// <param name="isPrepared">False while the checkout and evidence of this review are still being prepared.</param>
internal sealed class ReviewSteps(
    ReviewJob job,
    IReadOnlyList<AgentActivityEntry> agents,
    IReadOnlyList<ReviewerOutcome> reviewers,
    int reviewerCount,
    DiagnosticsReport? diagnostics,
    bool isPrepared,
    ReviewClock clock,
    DateTimeOffset now)
{
    public const string BuildCheck = "Build check";
    public const string Verify = "Verify";

    public IReadOnlyList<ReviewStep> Create()
    {
        bool isRecheck = (job.EffectiveScope ?? job.Request.Scope.Kind) == ReviewScopeKind.Recheck;
        return isRecheck
            ? [CreatePrepare(), CreateVerify("rechecking earlier findings", waitsForBuild: false), CreatePublish()]
            :
            [
                CreatePrepare(),
                CreateBuild(),
                CreateReview(),
                CreateVerify("checking the candidates", waitsForBuild: diagnostics is null),
                CreatePublish()
            ];
    }

    private ReviewStep CreatePrepare()
    {
        // After a restart the checkout is prepared again while the saved stage stays.
        bool repeats = !isPrepared && job.Stage > JobStage.Preparing;
        ReviewStep step = Create("Prepare", JobStage.Preparing);
        return repeats
            ? step with { State = StepState.Working, Note = "repeating after an interruption", Elapsed = null }
            : step with { State = job.Stage <= JobStage.Preparing ? StepState.Working : StepState.Done };
    }

    private ReviewStep CreateBuild()
    {
        (StepState state, string note) = diagnostics is null
            ? job.Stage switch
            {
                < JobStage.Reviewing => (StepState.Waiting, string.Empty),
                < JobStage.Publishing => (StepState.Working, "running"),
                _ => (StepState.Attention, "did not finish")
            }
            : Describe(diagnostics);
        return new ReviewStep(BuildCheck, state, note, clock.GetBuildElapsed(now), null, []);
    }

    private ReviewStep CreateReview()
    {
        List<AgentLine> lines = CreateReviewerLines();
        int ended = lines.Count(line => line.State is AgentActivityState.Done or AgentActivityState.Failed);
        int failed = lines.Count(line => line.State == AgentActivityState.Failed);
        int total = Math.Max(reviewerCount, lines.Count);
        ReviewStep step = Create("Review", JobStage.Reviewing) with { Agents = lines };
        return step.State switch
        {
            StepState.Working when lines.Count == 0 => step with
            {
                Note = diagnostics is null ? "waiting for the build check" : "starting the reviewers"
            },
            StepState.Working => step with
            {
                Note = $"{ended} of {Widgets.Count(total, "reviewer")}{(failed > 0 ? $", {failed} failed" : string.Empty)}",
                Progress = (ended, total)
            },
            StepState.Done when lines.Count > 0 => step with
            {
                State = failed > 0 ? StepState.Attention : StepState.Done,
                Note = failed > 0
                    ? $"{ended - failed} of {Widgets.Count(total, "reviewer")}, {CountCandidates()}"
                    : $"{Widgets.Count(total, "reviewer")}, {CountCandidates()}"
            },
            _ => step
        };
    }

    /// <summary>Saved results count as finished, also when this process did not run the agent.</summary>
    private List<AgentLine> CreateReviewerLines()
    {
        List<AgentLine> lines = [];
        foreach (AgentActivityEntry entry in agents.Where(entry => entry.Role == AgentRole.Reviewer))
        {
            ReviewerOutcome? result = reviewers.FirstOrDefault(outcome => outcome.AgentKey == entry.AgentKey);

            // One conversation can need several turns. It has ended only when its result is saved.
            bool continues = entry.State == AgentActivityState.Done && result is null;
            lines.Add(CreateLine(continues ? entry with { State = AgentActivityState.Working } : entry, result));
        }

        IEnumerable<ReviewerOutcome> earlier = reviewers
            .Where(outcome => agents.All(entry => entry.Role != AgentRole.Reviewer || entry.AgentKey != outcome.AgentKey));
        lines.InsertRange(0, earlier.Select(outcome => new AgentLine(
            outcome.DisplayName,
            outcome.Requested?.Effort ?? string.Empty,
            outcome.Completed ? AgentActivityState.Done : AgentActivityState.Failed,
            outcome.Completed ? Widgets.Count(outcome.CandidateCount, "candidate") : outcome.FailureReason ?? "failed",
            outcome.Duration)));
        return lines;
    }

    private string CountCandidates() => Widgets.Count(reviewers.Sum(outcome => outcome.CandidateCount), "candidate");

    private ReviewStep CreateVerify(string work, bool waitsForBuild)
    {
        List<AgentLine> lines =
            [.. agents.Where(entry => entry.Role == AgentRole.Verifier).Select(entry => CreateLine(entry, null))];
        AgentLine? busy = lines.Find(line => line.State is AgentActivityState.Waiting or AgentActivityState.Working);
        ReviewStep step = Create(Verify, JobStage.Verifying) with { Agents = lines };
        return step.State switch
        {
            StepState.Working => step with
            {
                Note = busy is not null
                    ? busy.IsSecondOpinion ? "second opinion on the critical cases" : work
                    : lines.Count > 0 && waitsForBuild ? "waiting for the build check" : string.Empty
            },
            StepState.Done => step with
            {
                Note = string.Join(", ", lines
                    .Where(line => line.State == AgentActivityState.Done)
                    .Select(line => line.Name)
                    .Distinct())
            },
            _ => step
        };
    }

    private ReviewStep CreatePublish()
    {
        ReviewStep step = Create("Publish", JobStage.Publishing);
        return step.State == StepState.Working ? step with { Note = "writing to GitLab" } : step;
    }

    private ReviewStep Create(string name, JobStage stage)
    {
        // Later steps wait until the repeated preparation has ended.
        StepState state = job.Stage.CompareTo(stage) switch
        {
            < 0 => StepState.Waiting,
            0 => isPrepared || stage == JobStage.Preparing ? StepState.Working : StepState.Waiting,
            _ => StepState.Done
        };
        TimeSpan? elapsed = state == StepState.Waiting ? null : clock.GetElapsed(stage, now);
        return new ReviewStep(name, state, string.Empty, elapsed, null, []);
    }

    private AgentLine CreateLine(AgentActivityEntry entry, ReviewerOutcome? result) => CreateLine(entry, result, now);

    public static AgentLine CreateLine(AgentActivityEntry entry, ReviewerOutcome? result, DateTimeOffset now) => new(
        entry.DisplayName,
        entry.Effort,
        entry.State,
        ReviewText.Describe(entry, result),
        entry.StartedAt is { } started ? (entry.FinishedAt ?? now) - started : null,
        entry.IsSecondOpinion);

    /// <summary>A failed build is a result, not a problem of the reviewer. The worst check decides.</summary>
    private static (StepState State, string Note) Describe(DiagnosticsReport report)
    {
        DiagnosticCheck[] relevant = [.. report.Checks.Where(check => check.State != DiagnosticState.NotApplicable)];
        if (relevant.Length == 0)
        {
            return (StepState.Done, "nothing to check");
        }

        if (relevant.FirstOrDefault(check => check.State == DiagnosticState.Failed) is { } failed)
        {
            return (StepState.Failed, $"failed: {failed.Summary}");
        }

        return relevant.FirstOrDefault(check => check.State == DiagnosticState.Skipped) is { } skipped
            ? (StepState.Attention, $"not checked: {skipped.Summary}")
            : (StepState.Done, "passed");
    }
}
