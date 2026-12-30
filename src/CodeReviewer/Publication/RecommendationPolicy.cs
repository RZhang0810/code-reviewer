namespace CodeReviewer.Publication;

/// <summary>
/// Turns review evidence and GitLab facts into the advisory recommendation. It is pure and runs no model. Every
/// applicable reason is kept, and the one with the highest precedence decides the recommendation.
/// </summary>
/// <remarks>
/// Ready requires a complete, published full review of the current revision. With that coverage the summary excludes
/// earlier findings whose threads a person resolved if no outcome for this revision mentions them. A later finding
/// reply keeps the issue in the recommendation while the bot remains the recorded resolver of that reply.
/// Stored statuses stay unchanged. Unknown discussion data never removes a blocker.
/// </remarks>
public static class RecommendationPolicy
{
    public static Recommendation Evaluate(RecommendationInput input) => Evaluate(input, forApproval: false);

    internal static Recommendation Evaluate(RecommendationInput input, bool forApproval)
    {
        MergeRequestSnapshot snapshot = input.Snapshot;
        List<RecommendationReason> reasons = [];
        if (!snapshot.IsOpen)
        {
            Add(reasons, RecommendationKind.Blocked, "The merge request is not open.");
            return new Recommendation(RecommendationKind.Blocked, reasons);
        }

        ReviewOutcome[] current = [.. input.Outcomes.Where(outcome => outcome.Revision == snapshot.Revision)];
        AddCoverage(input, current, reasons);
        AddFindings(input, current, reasons);
        AddUncertainties(current, reasons);
        AddDiagnostics(current, reasons);
        AddPipeline(input, reasons);
        if (!forApproval)
        {
            AddApprovals(snapshot, reasons);
        }

        AddMergeability(snapshot, reasons, forApproval);
        AddMissingData(snapshot, reasons);

        if (reasons.Count == 0)
        {
            Add(reasons, RecommendationKind.Ready, "A complete full review covers the current commit and all applicable checks pass.");
        }

        RecommendationReason[] ordered = [.. reasons.OrderBy(reason => reason.Kind)];
        return new Recommendation(ordered[0].Kind, ordered);
    }

    private static void AddCoverage(
        RecommendationInput input,
        IReadOnlyList<ReviewOutcome> current,
        List<RecommendationReason> reasons)
    {
        if (input.ActiveJob is not null)
        {
            Add(reasons, RecommendationKind.Pending, "A review is in progress.");
        }

        if (input.Snapshot.Revision is null)
        {
            Add(reasons, RecommendationKind.Inconclusive, "GitLab did not provide the current revision.");
            return;
        }

        if (current.Any(IsCompleteFullReview))
        {
            return;
        }

        if (current.Count == 0 && input.Outcomes.Count > 0)
        {
            // A newer focused, incremental or recheck result for the current revision makes the old full review a
            // coverage gap instead, so that blockers found on the current revision decide the recommendation.
            Add(reasons, RecommendationKind.Outdated, "The merge request changed after the last review.");
        }

        // A full review that is running right now is awaited and not missing.
        bool awaited = input.ActiveJob is not null && ReviewLabels.Scope(input.ActiveJob) == ReviewScopeKind.Full;
        if (!awaited)
        {
            Add(reasons, RecommendationKind.Inconclusive, DescribeMissingCoverage(input, current));
        }
    }

    /// <summary>A failed, cancelled or superseded run has no outcome, so it can never satisfy this.</summary>
    internal static bool IsCompleteFullReview(ReviewOutcome outcome) =>
        outcome is { EffectiveScope: ReviewScopeKind.Full, State: JobState.Completed, PublicationCompleted: true }
        && outcome.IncompleteReasons.Count == 0;

    private static string DescribeMissingCoverage(RecommendationInput input, IReadOnlyList<ReviewOutcome> current)
    {
        ReviewOutcome? full = current.FirstOrDefault(outcome => outcome.EffectiveScope == ReviewScopeKind.Full);
        if (full is not null)
        {
            return full.IncompleteReasons.Count > 0
                ? $"The full review is partial: {string.Join(" ", full.IncompleteReasons.Take(3))}"
                : "The results of the full review were not published completely.";
        }

        if (input.LastUnsuccessfulJob is not null)
        {
            return $"The last run {ReviewLabels.Ended(input.LastUnsuccessfulJob.State)}, and no complete full review covers the current commit.";
        }

        return current.Count > 0
            ? "Only a limited review covers the current commit. A complete full review is needed."
            : "No full review covers the current commit yet.";
    }

    private static void AddFindings(
        RecommendationInput input,
        IReadOnlyList<ReviewOutcome> current,
        List<RecommendationReason> reasons)
    {
        Finding[] blocking = [.. input.Findings.Where(FindingEvidence.IsBlocking)];
        ILookup<bool, Finding> open = blocking
            .Where(finding => finding.Status == FindingStatus.Open)
            .ToLookup(finding => current.Any(outcome => FindingEvidence.Mentions(outcome, finding.IssueId)));
        Finding[] confirmed = [.. open[true]];
        int earlier = open[false].Count();
        int uncertain = blocking.Count(finding => finding.Status == FindingStatus.Uncertain);

        if (confirmed.Length > 0)
        {
            string counts = string.Join(
                ", ",
                confirmed.GroupBy(finding => finding.Priority).OrderBy(group => group.Key).Select(group => $"{group.Key}: {group.Count()}"));
            Add(reasons, RecommendationKind.Blocked, $"Confirmed blocking findings are open ({counts}).");
        }

        if (earlier > 0)
        {
            Add(
                reasons,
                RecommendationKind.Blocked,
                $"Blocking findings from an earlier run are still open and were not rechecked ({earlier}). A recheck can confirm the fix.");
        }

        if (uncertain > 0)
        {
            Add(reasons, RecommendationKind.Inconclusive, $"Potentially blocking findings could not be settled ({uncertain}).");
        }
    }

    /// <summary>
    /// A complete full review replaces earlier review questions for the same revision. Recheck questions belong to
    /// known findings, so AddFindings already accounts for them through each finding's latest status.
    /// </summary>
    private static void AddUncertainties(IReadOnlyList<ReviewOutcome> current, List<RecommendationReason> reasons)
    {
        ReviewOutcome? complete = current.FirstOrDefault(IsCompleteFullReview);
        int count = current
            .TakeWhile(outcome => outcome.JobId != complete?.JobId)
            .Concat(complete is null ? [] : [complete])
            .Where(outcome => outcome.EffectiveScope != ReviewScopeKind.Recheck)
            .SelectMany(outcome => outcome.Uncertainties)
            .Count(item => item.PotentialBlocker);
        if (count > 0)
        {
            Add(reasons, RecommendationKind.Inconclusive, $"Verification could not settle potential blockers ({count}).");
        }
    }

    /// <summary>
    /// Uses the newest diagnostics of the current revision. A failure that already existed before the merge request is
    /// reported in the coverage details but does not block. A skipped required check already makes the review partial.
    /// </summary>
    private static void AddDiagnostics(IReadOnlyList<ReviewOutcome> current, List<RecommendationReason> reasons)
    {
        IReadOnlyList<DiagnosticCheck> checks = current
            .Select(outcome => outcome.Diagnostics.Checks)
            .FirstOrDefault(candidates => candidates.Count > 0) ?? [];
        string failed = string.Join(", ", checks.Where(IsRequiredFailure).Select(check => check.Name));
        if (failed.Length > 0)
        {
            Add(reasons, RecommendationKind.Blocked, $"A required check failed: {failed}.");
        }
    }

    private static bool IsRequiredFailure(DiagnosticCheck check) =>
        check is { Required: true, State: DiagnosticState.Failed }
        && (check.Messages.Count == 0
            || check.Messages.Any(message => message.Provenance != DiagnosticProvenance.PreExisting));

    /// <summary>
    /// A missing pipeline is Inconclusive and not Pending, because nothing shows that one will ever start. When neither
    /// the project's settings nor GitLab require CI, an optional pipeline does not count.
    /// </summary>
    private static void AddPipeline(RecommendationInput input, List<RecommendationReason> reasons)
    {
        if (input.CiPolicy == CiPolicy.NotRequired)
        {
            return;
        }

        CiSnapshot ci = input.Snapshot.Ci;
        switch (ci.State)
        {
            case CiState.Failed:
                Add(reasons, RecommendationKind.Blocked, ci.Detail);
                break;
            case CiState.Unknown or CiState.Missing:
                Add(reasons, RecommendationKind.Inconclusive, ci.Detail);
                break;
            case CiState.Pending:
                Add(reasons, RecommendationKind.Pending, ci.Detail);
                break;
        }
    }

    private static void AddApprovals(MergeRequestSnapshot snapshot, List<RecommendationReason> reasons)
    {
        if (snapshot.Approvals is { Available: true, Satisfied: false } approvals)
        {
            string detail = approvals.Remaining > 0
                ? $"Required approvals are missing ({approvals.Remaining} of {approvals.Required})."
                : "The approval rules are not satisfied yet.";
            Add(reasons, RecommendationKind.Pending, detail);
        }
    }

    private static void AddMergeability(MergeRequestSnapshot snapshot, List<RecommendationReason> reasons, bool forApproval)
    {
        if (snapshot.HasConflicts == true)
        {
            Add(reasons, RecommendationKind.Blocked, "The source and target branches have conflicts.");
        }
        else if (snapshot.HasConflicts is null)
        {
            Add(reasons, RecommendationKind.Pending, "GitLab has not finished checking for conflicts.");
        }

        if (snapshot.Draft)
        {
            Add(reasons, RecommendationKind.Pending, "The merge request is a draft.");
        }

        bool openDiscussions = snapshot is { DiscussionsMustBeResolved: true, OpenDiscussions: > 0 };
        if (openDiscussions)
        {
            Add(reasons, RecommendationKind.Pending, $"Open discussions must be resolved ({snapshot.OpenDiscussions}).");
        }

        string status = snapshot.DetailedMergeStatus;
        if (forApproval && status == "not_approved")
        {
            return;
        }

        if (!MergeStatusRules.TryGet(status, out string? text, out RecommendationKind kind))
        {
            Add(reasons, RecommendationKind.Inconclusive, $"GitLab reports an unrecognized merge status ({status}).");
        }
        else if (kind != RecommendationKind.Ready && !IsAlreadyExplained(status, snapshot, openDiscussions, reasons))
        {
            Add(reasons, kind, text);
        }
    }

    /// <summary>Avoids saying the same thing twice when the merge status repeats a condition with a better explanation.</summary>
    private static bool IsAlreadyExplained(
        string status,
        MergeRequestSnapshot snapshot,
        bool openDiscussions,
        List<RecommendationReason> reasons) => status switch
    {
        "conflict" or "broken_status" => snapshot.HasConflicts == true,
        "checking" or "unchecked" => snapshot.HasConflicts is null,
        "draft_status" => snapshot.Draft,
        "discussions_not_resolved" => openDiscussions,
        "not_approved" => snapshot.Approvals is { Available: true, Satisfied: false },
        "ci_must_pass" or "ci_still_running" => reasons.Any(reason => reason.Text == snapshot.Ci.Detail),
        _ => false
    };

    private static void AddMissingData(MergeRequestSnapshot snapshot, List<RecommendationReason> reasons)
    {
        IEnumerable<string> missing = snapshot.Approvals.Available
            ? snapshot.Unavailable
            : snapshot.Unavailable.Append(MergeRequestSnapshotReader.ApprovalsName);
        string names = string.Join(", ", missing.Distinct(StringComparer.Ordinal));
        if (names.Length > 0)
        {
            Add(reasons, RecommendationKind.Inconclusive, $"GitLab data is not available: {names}.");
        }
    }

    private static void Add(List<RecommendationReason> reasons, RecommendationKind kind, string text) =>
        reasons.Add(new RecommendationReason(kind, text));
}
