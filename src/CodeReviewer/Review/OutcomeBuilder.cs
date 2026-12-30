namespace CodeReviewer.Review;

/// <summary>Builds the stored outcome and decides whether the review is complete or partial.</summary>
internal sealed class OutcomeBuilder(TimeProvider time)
{
    /// <param name="context">The review.</param>
    /// <param name="reviewers">All reviewer results, including failed ones.</param>
    /// <param name="verification">Settled verification.</param>
    /// <param name="findings">Published findings.</param>
    /// <param name="uncertainties">Open questions from verification.</param>
    /// <param name="rechecks">Rechecked issues not already confirmed by this review.</param>
    /// <param name="verifications">Decisions of the recheck verifiers.</param>
    /// <param name="diagnostics">Final diagnostics.</param>
    /// <param name="publicationProblem">Publishable reason why findings are not all published, or null.</param>
    /// <param name="recheckProblem">Publishable reason why rechecks are not all published, or null.</param>
    public ReviewOutcome CreateForReview(
        ReviewContext context,
        ReviewerResults reviewers,
        VerificationResult verification,
        IReadOnlyList<Finding> findings,
        IReadOnlyList<UncertainItem> uncertainties,
        IReadOnlyList<RecheckResult> rechecks,
        IReadOnlyList<VerificationOutcome> verifications,
        DiagnosticsReport diagnostics,
        string? publicationProblem,
        string? recheckProblem)
    {
        ReviewCoverage coverage = CoverageCalculator.Calculate(context.Evidence, reviewers);
        List<string> reasons =
        [
            .. DescribeReviewers(reviewers),
            .. DescribeCoverage(coverage),
            .. DescribeVerification(verification),
            .. DescribeRechecks(verifications),
            .. DescribeDiagnostics(diagnostics)
        ];
        AddWhen(reasons, publicationProblem);
        AddWhen(reasons, recheckProblem);

        return Create(context, reasons, verification.Outcome, coverage, diagnostics) with
        {
            Reviewers = reviewers.Records.Select(record => record.Outcome).ToList(),
            Findings = findings,
            Rechecks = rechecks,
            RecheckVerifications = verifications,
            AutoApprovalEnabled = context.Scope == ReviewScopeKind.Full && context.Project.Settings.AutoApprove,
            AutoMergeEnabled = context.Scope == ReviewScopeKind.Full
                && context.Project.Settings is { AutoApprove: true, AutoMerge: true },
            Metadata = verification.Metadata,
            Uncertainties = uncertainties
        };
    }

    public ReviewOutcome CreateForRecheck(
        ReviewContext context,
        RecheckStageResult recheck,
        IReadOnlyList<Finding> stillPresent,
        string? publicationProblem)
    {
        // A recheck covers only its issues, so it reports no file coverage that could look like a review.
        ReviewCoverage coverage = new(0, 0, [], [], CoverageCalculator.GetGaps(context.Evidence));
        List<string> reasons = [.. coverage.Gaps, .. DescribeRechecks(recheck.Verifications)];
        AddWhen(reasons, publicationProblem);

        return Create(context, reasons, recheck.Verifications[0], coverage, DiagnosticsReport.Empty) with
        {
            Findings = stillPresent,
            Rechecks = recheck.Results,
            RecheckVerifications = recheck.Verifications,
            Uncertainties = recheck.Uncertainties
        };
    }

    private ReviewOutcome Create(
        ReviewContext context,
        List<string> reasons,
        VerificationOutcome verification,
        ReviewCoverage coverage,
        DiagnosticsReport diagnostics)
    {
        DateTimeOffset now = time.GetUtcNow();
        return new ReviewOutcome
        {
            JobId = context.Job.Id,
            MergeRequest = context.MergeRequest,
            Revision = context.Revision,
            Depth = context.Depth,
            RequestedScope = context.Job.Request.Scope,
            EffectiveScope = context.Scope,
            ScopeNote = context.Job.ScopeNote,
            State = reasons.Count == 0 ? JobState.Completed : JobState.Partial,
            IncompleteReasons = reasons,
            Reviewers = [],
            Verification = verification,
            Coverage = coverage,
            Findings = [],
            Metadata = MetadataAssessment.NotVerified,
            Uncertainties = [],
            Diagnostics = diagnostics,
            StartedAt = context.Job.StartedAt ?? context.Job.CreatedAt,
            FinishedAt = now
        };
    }

    private static IEnumerable<string> DescribeReviewers(ReviewerResults reviewers) => reviewers.Records
        .Where(record => !record.Outcome.Completed)
        .Select(record => $"{record.Outcome.DisplayName} did not complete its assessment: {record.Outcome.FailureReason}.");

    private static IEnumerable<string> DescribeCoverage(ReviewCoverage coverage)
    {
        if (coverage.MissingFiles.Count > 0)
        {
            yield return $"{coverage.MissingFiles.Count} of {coverage.EligibleFiles} eligible files were not covered "
                + "by every reviewer.";
        }

        foreach (string gap in coverage.Gaps)
        {
            yield return gap;
        }
    }

    private static IEnumerable<string> DescribeVerification(VerificationResult verification)
    {
        if (!verification.Outcome.Completed)
        {
            yield return verification.Outcome.FailureReason ?? "Verification is incomplete.";
        }

        if (verification.WithheldCandidates > 0)
        {
            yield return $"{verification.WithheldCandidates} proposed finding(s) are withheld because nobody could verify them.";
        }
    }

    private static IEnumerable<string> DescribeDiagnostics(DiagnosticsReport diagnostics) => diagnostics.Checks
        .Where(check => check.Required && check.State == DiagnosticState.Skipped)
        .Select(check => $"The required check \"{check.Name}\" did not run: {check.Summary}");

    private static IEnumerable<string> DescribeRechecks(IReadOnlyList<VerificationOutcome> verifications) =>
        verifications.Where(batch => !batch.Completed)
            .Select(batch => $"Incomplete recheck. {batch.FailureReason}");

    private static void AddWhen(List<string> reasons, string? reason)
    {
        if (reason is not null)
        {
            reasons.Add(reason);
        }
    }
}
