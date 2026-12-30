namespace CodeReviewer.Publication;

/// <summary>A clean review can wait for GitLab. A changed or incomplete review invalidates an earlier approval.</summary>
/// <param name="MergeEnabled">True when automatic merging was already on during the review.</param>
internal sealed record ApprovalDecision(Guid? JobId, string? Hold, bool Invalidated = false, bool MergeEnabled = false)
{
    public static ApprovalDecision Evaluate(RecommendationInput input)
    {
        MergeRequestSnapshot snapshot = input.Snapshot;
        if (!snapshot.IsOpen || snapshot.Revision is null)
        {
            return new(null, snapshot.IsOpen ? "Revision unavailable" : "Review ended");
        }

        if (input.ActiveJob is not null)
        {
            return new(null, "Review in progress");
        }

        if (input.LastUnsuccessfulJob is not null)
        {
            return new(null, "Latest review did not finish", Invalidated: true);
        }

        foreach (ReviewOutcome outcome in input.Outcomes.Where(outcome => outcome.Revision == snapshot.Revision))
        {
            if (outcome.State != JobState.Completed || !outcome.PublicationCompleted || outcome.IncompleteReasons.Count > 0
                || !outcome.Coverage.IsComplete || !outcome.Verification.Completed
                || outcome.Reviewers.Any(reviewer => !reviewer.Completed)
                || outcome.RecheckVerifications.Any(batch => !batch.Completed))
            {
                return new(null, "Incomplete review", Invalidated: true);
            }

            if (outcome.Rechecks.Any(result => result.Verdict == RecheckVerdict.Uncertain)
                || outcome.Uncertainties.Count > 0)
            {
                return new(null, "Verification inconclusive", Invalidated: true);
            }

            if (outcome.Diagnostics.Checks.Any(check =>
                check.Required && check.State is DiagnosticState.Failed or DiagnosticState.Skipped))
            {
                return new(null, "Required check did not pass", Invalidated: true);
            }

            if (outcome.Findings.Count > 0 || outcome.Rechecks.Any(result => result.Verdict == RecheckVerdict.StillPresent))
            {
                return new(null, "Clean full review required", Invalidated: true);
            }

            if (outcome.EffectiveScope != ReviewScopeKind.Full)
            {
                continue;
            }

            if (!outcome.AutoApprovalEnabled)
            {
                return new(null, "Advisory review");
            }

            // Never use the display filter for this decision. Resolving a thread alone cannot establish a fix.
            if (input.Findings.Any(finding => finding.Status is FindingStatus.Open or FindingStatus.Uncertain))
            {
                return new(null, "Recheck required", Invalidated: true);
            }

            Recommendation checks = RecommendationPolicy.Evaluate(input, forApproval: true);
            if (checks.Kind != RecommendationKind.Ready)
            {
                string reason = checks.Kind == RecommendationKind.Pending
                    && input.CiPolicy == CiPolicy.Required && snapshot.Ci.State == CiState.Pending
                    ? "⏳ Awaiting pipeline"
                    : checks.Reasons[0].Text;
                return new(outcome.JobId, reason, MergeEnabled: outcome.AutoMergeEnabled);
            }

            return new(outcome.JobId, null, MergeEnabled: outcome.AutoMergeEnabled);
        }

        return new(null, "Full review required");
    }
}
