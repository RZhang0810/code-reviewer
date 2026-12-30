namespace CodeReviewer.Publication;

/// <summary>Renders the evidence of one review for the collapsed part of the summary: files, reviewers, verification, diagnostics and timing.</summary>
internal sealed class CoverageRenderer(PublicText text)
{
    private const int MaximumFiles = 50;
    private const int MaximumNotes = 20;
    private const int MaximumMessages = 20;
    private const string NotConfirmed = "not confirmed";

    public void Append(MarkdownBuilder content, ReviewOutcome outcome)
    {
        AppendFiles(content, outcome.Coverage);
        AppendReviewers(content, outcome.Reviewers);
        if (outcome.EffectiveScope != ReviewScopeKind.Recheck || outcome.RecheckVerifications.Count == 0)
        {
            AppendVerification(content, outcome, outcome.Verification, "Verification");
        }

        foreach (VerificationOutcome batch in outcome.RecheckVerifications)
        {
            AppendVerification(content, outcome, batch, "Earlier findings rechecked");
        }
        AppendDiagnostics(content, outcome.Diagnostics);
        content.Block(
            $"Started {ReviewLabels.Time(outcome.StartedAt)}, finished {ReviewLabels.Time(outcome.FinishedAt)}, "
            + $"elapsed {ReviewLabels.Duration(outcome.FinishedAt - outcome.StartedAt)}.");
    }

    private void AppendFiles(MarkdownBuilder content, ReviewCoverage coverage)
    {
        content.Block($"**Files:** {coverage.ReviewedFiles} of {coverage.EligibleFiles} eligible files reviewed.");
        content.List("Eligible files that were not covered:", coverage.MissingFiles, MaximumFiles, path => text.Inline(path, 400));
        content.List("Gaps:", coverage.Gaps, MaximumNotes, gap => text.Inline(gap));
        content.List("Files left out:", coverage.Excluded, MaximumFiles, DescribeSkipped);
    }

    private string DescribeSkipped(SkippedFile file) =>
        $"{text.Inline(file.Path, 400)}: {text.Inline(file.Reason)}{(file.Expected ? string.Empty : " (coverage gap)")}";

    private void AppendReviewers(MarkdownBuilder content, IReadOnlyList<ReviewerOutcome> reviewers)
    {
        if (reviewers.Count == 0)
        {
            return;
        }

        content.Block("**Reviewers**");
        content.Table(
            ["Reviewer", "Result", "Files", "Candidates", "Requested", "Confirmed", "Time"],
            reviewers.Select(reviewer => new[]
            {
                text.Inline(reviewer.DisplayName),
                DescribeResult(reviewer),
                reviewer.InspectedFiles.Count.ToString(),
                reviewer.CandidateCount + (reviewer.TruncatedFindings ? " (more were left out)" : string.Empty),
                DescribeSettings(reviewer.Requested, "not recorded"),
                DescribeSettings(reviewer.Effective, NotConfirmed),
                ReviewLabels.Duration(reviewer.Duration)
            }));
        content.List(
            "Reported limitations and skipped files:",
            [.. reviewers.SelectMany(DescribeLimitations)],
            MaximumNotes,
            item => item);
    }

    private string DescribeResult(ReviewerOutcome reviewer)
    {
        if (reviewer.Completed)
        {
            return "Complete";
        }

        string reason = text.Inline(reviewer.FailureReason);
        return reason.Length > 0 ? $"Incomplete: {reason}" : "Incomplete";
    }

    private IEnumerable<string> DescribeLimitations(ReviewerOutcome reviewer)
    {
        string name = text.Inline(reviewer.DisplayName);
        return reviewer.Limitations.Select(limitation => $"{name}: {text.Inline(limitation)}")
            .Concat(reviewer.SkippedFiles.Select(file => $"{name}: {DescribeSkipped(file)}"));
    }

    private string DescribeSettings(AgentSettingsReport? settings, string missing)
    {
        if (settings is null)
        {
            return missing;
        }

        string model = settings.Model is null ? $"model {missing}" : text.Inline(settings.Model);
        string effort = settings.Effort is null ? $"effort {missing}" : text.Inline(settings.Effort);
        return $"{model}, {effort}";
    }

    private void AppendVerification(MarkdownBuilder content, ReviewOutcome outcome, VerificationOutcome verification, string heading)
    {
        string reason = text.Inline(verification.FailureReason);
        string state = verification.Completed ? "Complete" : reason.Length > 0 ? $"Incomplete: {reason}" : "Incomplete";
        List<string> items = [state];
        if (verification.PrimaryVerifier is not null)
        {
            items.Add(
                $"Primary verifier: {DescribeAgent(outcome, verification.PrimaryVerifier)}. "
                + $"Requested: {DescribeSettings(verification.Requested, "not recorded")}. "
                + $"Confirmed: {DescribeSettings(verification.Effective, NotConfirmed)}");
        }

        if (verification.AlternateVerifier is not null)
        {
            items.Add($"Second opinion: {DescribeAgent(outcome, verification.AlternateVerifier)}, {verification.SecondOpinions} candidates");
        }

        string[] counts =
        [
            .. verification.Counts
                .Where(count => count.Value > 0)
                .OrderBy(count => count.Key)
                .Select(count => $"{ReviewLabels.Disposition(count.Key)}: {count.Value}")
        ];
        if (counts.Length > 0)
        {
            items.Add($"Decisions: {string.Join(", ", counts)}");
        }

        content.Block($"**{heading}**");
        content.List(items);
    }

    /// <summary>Verifiers can be stored by agent key. A reviewer with the same key supplies the readable name.</summary>
    private string DescribeAgent(ReviewOutcome outcome, string agent)
    {
        ReviewerOutcome? reviewer = outcome.Reviewers.FirstOrDefault(candidate => candidate.AgentKey == agent);
        return text.Inline(reviewer?.DisplayName ?? agent);
    }

    private void AppendDiagnostics(MarkdownBuilder content, DiagnosticsReport diagnostics)
    {
        if (diagnostics.Checks.Count == 0)
        {
            return;
        }

        content.Block("**Build and syntax checks**");
        content.Table(
            ["Check", "Result", "Required", "Details"],
            diagnostics.Checks.Select(check => new[]
            {
                text.Inline(check.Name),
                ReviewLabels.Check(check.State),
                check.Required ? "Yes" : "No",
                text.Inline(check.Summary, 500)
            }));
        content.List(
            "Messages:",
            [.. diagnostics.Checks.SelectMany(check => check.Messages).OrderBy(message => message.Provenance)],
            MaximumMessages,
            DescribeMessage);
    }

    private string DescribeMessage(DiagnosticMessage message)
    {
        string location = message.Path is null
            ? string.Empty
            : text.Inline(message.Line is null ? message.Path : $"{message.Path}:{message.Line}", 400) + " ";
        return $"{location}{text.Inline(message.Severity)} {text.Inline(message.Code)}: {text.Inline(message.Message)} "
            + $"({ReviewLabels.Provenance(message.Provenance)})";
    }
}
