using CodeReviewer.Models;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>
/// Re-evaluates earlier findings against the pinned source. Closing a blocking issue needs two verifiers that agree,
/// because one wrong answer would hide a blocker.
/// </summary>
internal sealed class RecheckStage(
    AgentTurns turns,
    IJobStore jobs,
    RecheckStore store,
    ReviewerSettings settings)
{
    private const int IssuesPerTurn = 15;

    public async Task<RecheckStageResult> RunAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<Finding> targets = context.Evidence.RecheckTargets;
        if (targets.Count == 0)
        {
            return new RecheckStageResult([], [], [], []);
        }

        List<AgentAssignment> verifiers = settings.Models.Verifiers.DistinctBy(verifier => verifier.Agent).ToList();
        if (verifiers.Count == 0)
        {
            throw new ReviewFailedException("No verifier is configured, so the findings cannot be rechecked.", retryable: false);
        }

        string assigned = await jobs.AssignPrimaryVerifierAsync(
            context.Job.Id,
            context.LeaseOwner,
            verifiers.Select(verifier => verifier.Agent).ToList(),
            cancellationToken);
        VerifierRoster roster = new(verifiers, assigned);
        List<RecheckResult> results = [];
        List<VerificationOutcome> verifications = [];
        foreach (Finding[] batch in targets.Chunk(IssuesPerTurn))
        {
            (List<RecheckResult> decisions, VerificationOutcome outcome) =
                await RunBatchAsync(context, roster, verifications.Count, [.. batch], cancellationToken);
            results.AddRange(decisions);
            verifications.Add(outcome);
        }

        return new RecheckStageResult(targets, results, DescribeUncertain(targets, results), verifications);
    }

    private async Task<(List<RecheckResult>, VerificationOutcome)> RunBatchAsync(
        ReviewContext context,
        VerifierRoster roster,
        int batch,
        List<Finding> issues,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<VerificationRecord> saved = await store.LoadAsync(context.Job.Id, batch, cancellationToken);
        VerificationRecord primary = saved.FirstOrDefault(record => !record.IsAlternate)
            ?? await RunPrimaryAsync(context, roster, batch, issues, cancellationToken);

        List<Finding> critical = issues.Where(issue => NeedsSecondOpinion(issue, FindResult(primary, issue))).ToList();
        VerificationRecord? alternate = critical.Count == 0
            ? null
            : saved.FirstOrDefault(record => record.IsAlternate)
                ?? await RunAlternateAsync(context, roster, batch, primary, critical, cancellationToken);
        return Settle(roster, issues, critical, primary, alternate);
    }

    private static bool NeedsSecondOpinion(Finding issue, RecheckResult? result) =>
        issue.Blocking && issue.Status != FindingStatus.Dismissed
            && result?.Verdict is RecheckVerdict.Fixed or RecheckVerdict.IntentionallyDismissed;

    private static RecheckResult? FindResult(VerificationRecord? record, Finding issue) =>
        record?.Rechecks.FirstOrDefault(result =>
            string.Equals(result.IssueId, issue.IssueId, StringComparison.OrdinalIgnoreCase));

    private async Task<VerificationRecord> RunPrimaryAsync(
        ReviewContext context,
        VerifierRoster roster,
        int batch,
        List<Finding> issues,
        CancellationToken cancellationToken)
    {
        List<string> problems = [];
        bool mayRecover = false;
        RecheckConversation? last = null;
        foreach (AgentAssignment verifier in roster.InOrder)
        {
            RecheckConversation conversation = new(turns, context, verifier, issues);
            VerificationRecord? record = await conversation.RunAsync(isAlternate: false, cancellationToken);
            if (record is not null)
            {
                await store.SaveAsync(context.Job.Id, batch, record, cancellationToken);
                return record;
            }

            last = conversation;
            mayRecover |= AgentTurns.MayRecover(conversation.LastStatus);
            problems.Add($"{turns.GetDisplayName(verifier.Agent)}: {AgentTurns.Describe(conversation.LastStatus)}");
        }

        // Failure of the additional pass must not discard an ordinary review's new findings.
        if (last is not null && context.Scope != ReviewScopeKind.Recheck)
        {
            VerificationRecord unanswered = last.CreateUnanswered(isAlternate: false);
            await store.SaveAsync(context.Job.Id, batch, unanswered, cancellationToken);
            return unanswered;
        }

        throw new ReviewFailedException(
            $"No verifier could recheck the findings. {string.Join("; ", problems)}.",
            mayRecover);
    }

    private async Task<VerificationRecord?> RunAlternateAsync(
        ReviewContext context,
        VerifierRoster roster,
        int batch,
        VerificationRecord primary,
        List<Finding> critical,
        CancellationToken cancellationToken)
    {
        AgentAssignment? verifier = roster.FindAlternate(primary.AgentKey);
        if (verifier is null)
        {
            return null;
        }

        RecheckConversation conversation = new(turns, context, verifier, critical);
        VerificationRecord record = await conversation.RunAsync(isAlternate: true, cancellationToken)
            ?? conversation.CreateUnanswered(isAlternate: true);
        await store.SaveAsync(context.Job.Id, batch, record, cancellationToken);
        return record;
    }

    private (List<RecheckResult>, VerificationOutcome) Settle(
        VerifierRoster roster,
        List<Finding> issues,
        List<Finding> critical,
        VerificationRecord primary,
        VerificationRecord? alternate)
    {
        int undecided = issues.Count(issue => FindResult(primary, issue) is null);
        int missing = critical.Count(issue => FindResult(alternate, issue) is null);
        List<RecheckResult> results = issues
            .Select(issue => SettleIssue(
                issue,
                FindResult(primary, issue),
                FindResult(alternate, issue),
                needsSecondOpinion: critical.Contains(issue)))
            .ToList();

        List<string> problems = [];
        if (undecided > 0)
        {
            problems.Add($"{undecided} issue(s) have no valid result.");
        }

        if (missing > 0)
        {
            problems.Add($"{missing} required second opinion(s) are missing.");
        }

        VerificationOutcome outcome = new()
        {
            Completed = undecided == 0 && missing == 0,
            FailureReason = problems.Count == 0 ? null : string.Join(" ", problems),
            PrimaryVerifier = turns.DescribePrimary(roster, primary.AgentKey),
            AlternateVerifier = alternate is { Rechecks.Count: > 0 } ? turns.GetDisplayName(alternate.AgentKey) : null,
            SecondOpinions = critical.Count,
            Requested = primary.Requested,
            Effective = primary.Effective,
            Counts = new Dictionary<FindingDisposition, int>()
        };
        return (results, outcome);
    }

    private static RecheckResult SettleIssue(
        Finding issue,
        RecheckResult? primary,
        RecheckResult? alternate,
        bool needsSecondOpinion)
    {
        if (primary is null)
        {
            return new RecheckResult(issue.IssueId, RecheckVerdict.Uncertain, "The verifier gave no valid result for this issue.");
        }

        if (!needsSecondOpinion || alternate?.Verdict == primary.Verdict)
        {
            return primary;
        }

        string evidence = alternate is null
            ? $"One check found: {primary.Evidence}\n\nA required second check of this blocking issue is missing."
            : $"Two independent checks disagree.\n\n{primary.Verdict}: {primary.Evidence}\n\n{alternate.Verdict}: {alternate.Evidence}";
        return new RecheckResult(issue.IssueId, RecheckVerdict.Uncertain, evidence);
    }

    private static List<UncertainItem> DescribeUncertain(IReadOnlyList<Finding> issues, List<RecheckResult> results) => issues
        .Zip(results)
        .Where(pair => pair.Second.Verdict == RecheckVerdict.Uncertain)
        .Select(pair => new UncertainItem(
            $"{pair.First.IssueId}: {pair.First.Title}",
            Location: null,
            pair.First.Priority,
            pair.Second.Evidence,
            pair.First.Blocking && pair.First.Status != FindingStatus.Dismissed))
        .ToList();
}
