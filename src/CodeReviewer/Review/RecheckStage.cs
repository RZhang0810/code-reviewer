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
    IReviewStore reviews,
    ReviewerSettings settings)
{
    public async Task<RecheckStageResult> RunAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        List<Finding> issues = SelectIssues(context.Evidence.PriorFindings);
        List<AgentAssignment> verifiers = settings.Models.Verifiers.DistinctBy(verifier => verifier.Agent).ToList();
        if (verifiers.Count == 0)
        {
            throw new ReviewFailedException("No verifier is configured, so the findings cannot be rechecked.", retryable: false);
        }

        IReadOnlyList<VerificationRecord> saved = await reviews.ListVerificationsAsync(context.Job.Id, cancellationToken);
        string assigned = await jobs.AssignPrimaryVerifierAsync(
            context.Job.Id,
            context.LeaseOwner,
            verifiers.Select(verifier => verifier.Agent).ToList(),
            cancellationToken);
        VerifierRoster roster = new(verifiers, assigned);
        VerificationRecord primary = saved.FirstOrDefault(record => !record.IsAlternate)
            ?? await RunPrimaryAsync(context, roster, issues, cancellationToken);

        List<Finding> critical = issues.Where(issue => NeedsSecondOpinion(issue, FindResult(primary, issue))).ToList();
        VerificationRecord? alternate = critical.Count == 0
            ? null
            : saved.FirstOrDefault(record => record.IsAlternate)
                ?? await RunAlternateAsync(context, roster, primary, critical, cancellationToken);
        return Settle(roster, issues, critical, primary, alternate);
    }

    /// <summary>Preparation already selected the issues and built the evidence for exactly this set.</summary>
    private static List<Finding> SelectIssues(IReadOnlyList<Finding> prior)
    {
        return prior.Count > 0
            ? prior.ToList()
            : throw new ReviewFailedException("There are no earlier findings to recheck.", retryable: false);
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
        List<Finding> issues,
        CancellationToken cancellationToken)
    {
        List<string> problems = [];
        bool mayRecover = false;
        foreach (AgentAssignment verifier in roster.InOrder)
        {
            RecheckConversation conversation = new(turns, context, verifier, issues);
            VerificationRecord? record = await conversation.RunAsync(isAlternate: false, cancellationToken);
            if (record is not null)
            {
                await reviews.SaveVerificationAsync(context.Job.Id, record, cancellationToken);
                return record;
            }

            mayRecover |= AgentTurns.MayRecover(conversation.LastStatus);
            problems.Add($"{turns.GetDisplayName(verifier.Agent)}: {AgentTurns.Describe(conversation.LastStatus)}");
        }

        throw new ReviewFailedException(
            $"No verifier could recheck the findings. {string.Join("; ", problems)}.",
            mayRecover);
    }

    private async Task<VerificationRecord?> RunAlternateAsync(
        ReviewContext context,
        VerifierRoster roster,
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
            ?? conversation.CreateUnanswered();
        await reviews.SaveVerificationAsync(context.Job.Id, record, cancellationToken);
        return record;
    }

    private RecheckStageResult Settle(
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
        return new RecheckStageResult(issues, results, DescribeUncertain(issues, results), outcome);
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

    private static List<UncertainItem> DescribeUncertain(List<Finding> issues, List<RecheckResult> results) => issues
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
