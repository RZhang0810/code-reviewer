namespace CodeReviewer.Publication;

/// <summary>
/// Renders the Code Review note from saved results and GitLab facts. It never shows the time of a refresh, so
/// unchanged data gives identical text and the note is not edited.
/// </summary>
internal sealed class SummaryRenderer(PublicText text, FindingRenderer findings, CoverageRenderer coverage)
{
    private const int MaximumRows = 100;
    private const int MaximumReasons = 15;
    private const int MaximumQuestions = 30;

    /// <summary>Optional details stop here, so the note stays far below GitLab's size limit.</summary>
    private const int DetailBudget = 120_000;

    private const int DetailFieldLength = 1000;

    /// <summary>While a review runs, the note is one short status line with any earlier result folded below it.</summary>
    public string Render(SummaryModel model)
    {
        MarkdownBuilder page = new();
        page.Heading(2, "Code Review");
        if (model.ActiveJob is not { } active)
        {
            AppendResult(page, model);
            return page.ToString();
        }

        page.Block(DescribeProgress(model, active));
        if (model.Full is not null || model.Later.Count > 0)
        {
            page.Details("Previous result", content => AppendResult(content, model));
        }

        return page.ToString();
    }

    private static string DescribeProgress(SummaryModel model, ReviewJob job)
    {
        if (job.State == JobState.Queued)
        {
            return "**Queued** · waiting to start";
        }

        string stage = job.Stage switch
        {
            JobStage.Reviewing => $"**Reviewing** · {model.FinishedReviewers} of {model.Reviewers} reviewers done",
            JobStage.Verifying => "**Verifying findings**",
            JobStage.Publishing or JobStage.Finished => "**Publishing results**",
            _ => "**Preparing**"
        };
        string elapsed = model.ActiveMinutes == 0 ? "just started" : $"{model.ActiveMinutes} min";
        string commit = job.Revision is null ? string.Empty : $" · {model.Links.FormatCommit(job.Revision.HeadSha)}";
        return $"{stage} · {elapsed}{commit}";
    }

    private void AppendResult(MarkdownBuilder page, SummaryModel model)
    {
        AppendVerdict(page, model);
        AppendLastRun(page, model);
        if (model.Full is not null)
        {
            AppendReviewed(page, model, model.Full);
        }

        AppendChecks(page, model);
        if (model.Full is not null)
        {
            AppendReview(page, model, model.Full);
        }

        foreach (ReviewOutcome outcome in model.Later)
        {
            page.Heading(3, DescribeTitle(outcome));
            AppendReviewed(page, model, outcome);
            page.Block($"Scope: {DescribeScope(outcome)}. {DescribeCompletion(outcome)}.");
            AppendReview(page, model, outcome);
        }

        AppendEarlierFindings(page, model);
        AppendMetadata(page, model);
    }

    /// <summary>The first line answers whether the merge request can be merged.</summary>
    private void AppendVerdict(MarkdownBuilder page, SummaryModel model)
    {
        if (!model.Snapshot.IsOpen)
        {
            page.Block($"**Merge request: {text.Inline(model.Snapshot.State)}.** A merge recommendation no longer applies.");
            return;
        }

        Recommendation recommendation = model.Recommendation;
        string verdict = recommendation.Kind switch
        {
            RecommendationKind.Ready => "**Mergeable**",
            RecommendationKind.Blocked => "**Not mergeable**",
            RecommendationKind.Pending => "**Not mergeable yet**",
            _ => "**Not confirmed as mergeable**"
        };
        string[] reasons = [.. recommendation.Reasons.Select(reason => text.Inline(reason.Text, 1000))];
        if (recommendation.Kind == RecommendationKind.Ready || reasons.Length == 0)
        {
            page.Block(verdict);
        }
        else if (reasons.Length == 1)
        {
            page.Block($"{verdict} — {reasons[0]}");
        }
        else
        {
            page.Block(verdict);
            page.List(reasons);
        }
    }

    private void AppendLastRun(MarkdownBuilder page, SummaryModel model)
    {
        if (model.LastUnsuccessfulJob is { } ended)
        {
            string detail = text.Inline(ended.Detail, 500);
            page.Block(
                $"**Last run:** {DescribeJob(ended)} {ReviewLabels.Ended(ended.State)}."
                + (detail.Length > 0 ? $" {detail}" : string.Empty));
        }

        if (model.Full is null)
        {
            page.Block("No full review has finished yet.");
        }
    }

    private string DescribeJob(ReviewJob job)
    {
        ReviewScopeKind scope = ReviewLabels.Scope(job);
        string focus = scope == ReviewScopeKind.Focused ? text.Inline(job.Request.Scope.Focus) : string.Empty;
        return $"{ReviewLabels.Depth(job.Request.Depth)} review, scope: {ReviewLabels.Scope(scope).ToLowerInvariant()}"
            + (focus.Length > 0 ? $" ({focus})" : string.Empty);
    }

    private void AppendReview(MarkdownBuilder page, SummaryModel model, ReviewOutcome outcome)
    {
        page.List("Why the result is partial:", outcome.IncompleteReasons, MaximumReasons, reason => text.Inline(reason, 500));
        AppendRechecks(page, model, outcome);
        AppendFindings(page, model, outcome);
        AppendUncertainties(page, outcome, model.Links);
        coverage.Append(page, outcome);
    }

    private static string DescribeTitle(ReviewOutcome outcome) => outcome.EffectiveScope switch
    {
        ReviewScopeKind.Full => "Later full review",
        ReviewScopeKind.Focused => "Focused review",
        ReviewScopeKind.Incremental => "Incremental review",
        _ => "Recheck"
    };

    private static void AppendReviewed(MarkdownBuilder page, SummaryModel model, ReviewOutcome outcome)
    {
        string commit = model.Links.FormatCommit(outcome.Revision.HeadSha);
        if (model.Snapshot.Revision is { } current && current != outcome.Revision)
        {
            commit += current.HeadSha == outcome.Revision.HeadSha
                ? " (outdated: the diff changed)"
                : $" (outdated, now at {model.Links.FormatCommit(current.HeadSha)})";
        }

        Finding[] open =
        [
            .. outcome.Findings.Select(model.WithLatestStatus)
                .Where(finding => finding.Status is FindingStatus.Open or FindingStatus.Uncertain)
        ];
        page.Block($"Reviewed {commit} · {CountFindings(open)}");
    }

    private static string CountFindings(IReadOnlyList<Finding> open)
    {
        int blocking = open.Count(FindingEvidence.IsBlocking);
        string counts = string.Join(", ", Enum.GetValues<FindingPriority>()
            .Select(priority => $"{priority}: {open.Count(finding => finding.Priority == priority)}"));
        return $"**{open.Count} open {(open.Count == 1 ? "finding" : "findings")}** · "
            + $"{blocking} blocking · {open.Count - blocking} non-blocking ({counts})";
    }

    private static string DescribeCompletion(ReviewOutcome outcome) => outcome switch
    {
        { State: not JobState.Completed } => "Partial",
        { PublicationCompleted: false } => "Complete but not completely published",
        _ => "Complete"
    };

    private string DescribeScope(ReviewOutcome outcome)
    {
        string scope = ReviewLabels.Scope(outcome.EffectiveScope).ToLowerInvariant();
        if (outcome.EffectiveScope == ReviewScopeKind.Focused)
        {
            scope += $": {text.Inline(outcome.RequestedScope.Focus)}";
        }

        if (outcome.RequestedScope.Kind != outcome.EffectiveScope)
        {
            scope += $", requested: {ReviewLabels.Scope(outcome.RequestedScope.Kind).ToLowerInvariant()}";
        }

        string note = text.Inline(outcome.ScopeNote?.TrimEnd('.'), 500);
        return note.Length > 0 ? $"{scope}. {note}" : scope;
    }

    private void AppendRechecks(MarkdownBuilder page, SummaryModel model, ReviewOutcome outcome)
    {
        if (outcome.Rechecks.Count == 0)
        {
            return;
        }

        page.Table(
            ["Finding", "Result", "Evidence"],
            outcome.Rechecks.OrderBy(result => result.IssueId, StringComparer.Ordinal).Take(MaximumRows).Select(result => new[]
            {
                model.Findings.TryGetValue(result.IssueId, out Finding? finding)
                    ? FormatTitle(finding, model.Links)
                    : text.Inline(result.IssueId),
                ReviewLabels.Verdict(result.Verdict),
                text.Inline(result.Evidence, 200)
            }));
        AppendOmitted(page, outcome.Rechecks.Count);
    }

    private void AppendFindings(MarkdownBuilder page, SummaryModel model, ReviewOutcome outcome)
    {
        Finding[] current = [.. outcome.Findings.Select(model.WithLatestStatus)];
        if (current.Length == 0)
        {
            return;
        }

        AppendFindingTable(page, model.Links, current, outcome.Revision);
        AppendDetails(page, model.Links, outcome.Revision, current);
    }

    private void AppendFindingTable(
        MarkdownBuilder page,
        GitLabLinks links,
        IReadOnlyList<Finding> items,
        RevisionIdentity? revision)
    {
        // The status needs a column only when it differs from what the line above says.
        bool showStatus = items.Any(finding => finding.Status != FindingStatus.Open);
        List<string> headers = ["Priority", "Finding", "Location", "Found by"];
        if (showStatus)
        {
            headers.Add("Status");
        }

        page.Table(headers, Sort(items).Take(MaximumRows).Select(finding => CreateRow(finding, revision, links, showStatus)));
        AppendOmitted(page, items.Count);
    }

    private string[] CreateRow(Finding finding, RevisionIdentity? revision, GitLabLinks links, bool showStatus)
    {
        List<string> cells =
        [
            FindingEvidence.IsBlocking(finding) ? $"**{finding.Priority} blocking**" : $"{finding.Priority}",
            FormatTitle(finding, links),
            FormatLocation(finding, revision, links),
            string.Join(", ", finding.Contributors.Select(name => text.Inline(name)))
        ];
        if (showStatus)
        {
            cells.Add(ReviewLabels.Status(finding.Status));
        }

        return [.. cells];
    }

    private string FormatTitle(Finding finding, GitLabLinks links) =>
        GitLabLinks.Format(text.Inline(finding.Title, 200), finding.NoteId is long noteId ? links.Note(noteId) : null);

    /// <summary>Only a matching revision supplies the base commit for a removed line. A finding stores just the head.</summary>
    private string FormatLocation(Finding finding, RevisionIdentity? revision, GitLabLinks links)
    {
        CodeLocation location = finding.Location;
        string? url = revision is not null && finding.LastSeenHeadSha == revision.HeadSha
            ? links.Location(location, revision)
            : location.Side == DiffSide.New
                ? links.File(finding.LastSeenHeadSha, location.Path, location.StartLine, location.EndLine)
                : null;

        // The link leads to the full path, so its text needs only the file name.
        return GitLabLinks.Format(findings.DescribeLocation(location, nameOnly: url is not null), url);
    }

    /// <summary>
    /// A finding without a thread is described here. That happens for advisory findings when the project requires
    /// every thread to be resolved, so that optional feedback cannot block a merge.
    /// </summary>
    private void AppendDetails(
        MarkdownBuilder page,
        GitLabLinks links,
        RevisionIdentity revision,
        IReadOnlyList<Finding> items)
    {
        Finding[] withoutThread =
            [.. Sort(items).Where(finding => finding.NoteId is null && finding.Status == FindingStatus.Open)];
        if (withoutThread.Length == 0)
        {
            return;
        }

        page.Details("Details of findings without a thread", content =>
        {
            for (int index = 0; index < withoutThread.Length; index++)
            {
                if (page.Length + content.Length > DetailBudget)
                {
                    content.Block($"{withoutThread.Length - index} more findings are listed only in the table.");
                    return;
                }

                Finding finding = withoutThread[index];
                bool linkLocation = finding.Location.Side == DiffSide.New || finding.LastSeenHeadSha == revision.HeadSha;
                RevisionIdentity locationRevision = revision with { HeadSha = finding.LastSeenHeadSha };
                content.Block(findings.RenderWithLocation(finding, locationRevision, links, DetailFieldLength, linkLocation));
            }
        });
    }

    private void AppendUncertainties(MarkdownBuilder page, ReviewOutcome outcome, GitLabLinks links)
    {
        UncertainItem[] items = [.. outcome.Uncertainties.OrderBy(item => item.Priority)];
        page.List(
            "**Open questions** (not confirmed defects)",
            items,
            MaximumQuestions,
            item => DescribeUncertainty(item, outcome.Revision, links));
        page.Details("Why these questions are open", content => content.List(
            string.Empty,
            items,
            MaximumQuestions,
            item => $"{text.Inline(item.Title)}: {text.Inline(item.Reason, 1500)}"));
    }

    private string DescribeUncertainty(UncertainItem item, RevisionIdentity revision, GitLabLinks links)
    {
        string location = item.Location is null
            ? string.Empty
            : $" ({findings.FormatLocation(item.Location, revision, links)})";
        string effect = item.PotentialBlocker ? ", potential blocker" : string.Empty;
        return $"{item.Priority}{effect}: {text.Inline(item.Title)}{location}";
    }

    /// <summary>Shows earlier findings separately according to whether their threads still affect the recommendation.</summary>
    private void AppendEarlierFindings(MarkdownBuilder page, SummaryModel model)
    {
        IEnumerable<ReviewOutcome> shown = model.Full is null ? model.Later : model.Later.Append(model.Full);
        HashSet<string> mentioned =
        [
            .. shown.SelectMany(outcome => outcome.Findings.Select(finding => finding.IssueId)
                .Concat(outcome.Rechecks.Select(result => result.IssueId)))
        ];
        Finding[] earlier =
        [
            .. model.Findings.Values.Where(finding =>
                finding.Status is FindingStatus.Open or FindingStatus.Uncertain
                && !mentioned.Contains(finding.IssueId)
                && !model.ResolvedEarlierIssueIds.Contains(finding.IssueId))
        ];
        if (earlier.Length > 0)
        {
            page.Heading(3, "Earlier findings that are still open");
            page.Block(CountFindings(earlier));
            AppendFindingTable(page, model.Links, earlier, revision: null);
        }

        if (model.ResolvedEarlierIssueIds.Count > 0)
        {
            IEnumerable<Finding> resolved = model.ResolvedEarlierIssueIds.Select(id => model.Findings[id]);
            page.Heading(3, "Earlier findings resolved by a person");
            page.Block("These findings were not rechecked on this revision and do not affect the recommendation.");
            page.Table(
                ["Priority", "Finding", "Last known location"],
                Sort(resolved).Take(MaximumRows).Select(finding => new[]
                {
                    $"{finding.Priority}",
                    FormatTitle(finding, model.Links),
                    FormatLocation(finding, null, model.Links)
                }));
            AppendOmitted(page, model.ResolvedEarlierIssueIds.Count);
        }
    }

    /// <summary>The check table already shows matching texts, so only a needed correction gets a section.</summary>
    private void AppendMetadata(MarkdownBuilder page, SummaryModel model)
    {
        if (model.Metadata is not { } outcome
            || outcome.Metadata is not { } metadata
            || (metadata.TitleAccurate != false && metadata.DescriptionAccurate != false))
        {
            return;
        }

        string fields = (metadata.TitleAccurate, metadata.DescriptionAccurate) switch
        {
            (false, false) => "Title and description need an update",
            (false, _) => "Title needs an update",
            _ => "Description needs an update"
        };
        string commit = model.Full?.Revision.HeadSha == outcome.Revision.HeadSha
            ? string.Empty
            : $" (checked at {model.Links.FormatCommit(outcome.Revision.HeadSha)})";
        page.Block($"**{fields}**{commit}: {text.Inline(metadata.Evidence, 600)}");
        if (metadata.TitleAccurate == false && !string.IsNullOrWhiteSpace(metadata.ProposedTitle))
        {
            page.Block($"**Suggested title** {text.Inline(metadata.ProposedTitle)}");
        }

        if (metadata.DescriptionAccurate == false && !string.IsNullOrWhiteSpace(metadata.ProposedDescription))
        {
            page.Details("Suggested description", content => content.Block(text.Code(metadata.ProposedDescription, "markdown")));
        }
    }

    private static string DescribeAccuracy(bool? accurate) => accurate switch
    {
        true => "Matches",
        false => "Needs an update",
        _ => "Not verified"
    };

    private void AppendChecks(MarkdownBuilder page, SummaryModel model)
    {
        MergeRequestSnapshot snapshot = model.Snapshot;
        List<string[]> rows = [];
        if (snapshot.IsOpen)
        {
            rows.Add(["Recommendation", $"{model.Recommendation.Kind} (advisory)"]);
        }

        if (model.Full is { } full)
        {
            rows.Add(
            [
                "Review",
                $"{DescribeCompletion(full)} · {ReviewLabels.Depth(full.Depth).ToLowerInvariant()} · "
                    + $"{full.Coverage.ReviewedFiles} of {full.Coverage.EligibleFiles} files"
            ]);
        }

        MetadataAssessment? metadata = model.Metadata?.Metadata;
        rows.Add(["MR title", DescribeAccuracy(metadata?.TitleAccurate)]);
        rows.Add(["MR description", DescribeAccuracy(metadata?.DescriptionAccurate)]);
        rows.Add(["Pipeline", GitLabLinks.Format($"{DescribeCi(snapshot.Ci.State)}", snapshot.Ci.PipelineUrl)]);
        rows.Add(["Merge conflicts", DescribeConflicts(snapshot.HasConflicts)]);
        rows.Add(["Approvals", DescribeApprovals(snapshot.Approvals)]);
        rows.Add(["Open discussions", DescribeDiscussions(snapshot)]);
        rows.Add(["Draft", snapshot.Draft ? "Yes" : "No"]);
        rows.Add(["GitLab merge status", DescribeMergeStatus(snapshot.DetailedMergeStatus)]);
        page.Table(["Check", "Result"], rows);
    }

    private static string DescribeCi(CiState state) => state switch
    {
        CiState.NotRequired => "Not required",
        _ => state.ToString()
    };

    private string DescribeApprovals(ApprovalSnapshot approvals)
    {
        if (!approvals.Available)
        {
            return "Not available";
        }

        string status = approvals switch
        {
            { Satisfied: false } => $"Missing: {approvals.Remaining} of {approvals.Required} required",
            { Required: 0 } => "None required",
            _ => $"Satisfied: {approvals.Required} required"
        };
        return approvals.ApprovedBy.Count == 0
            ? status
            : $"{status}. Approved by {string.Join(", ", approvals.ApprovedBy.Take(20).Select(name => text.Inline(name)))}";
    }

    private static string DescribeConflicts(bool? hasConflicts) => hasConflicts switch
    {
        true => "Yes",
        false => "No",
        _ => "Not known yet"
    };

    private static string DescribeDiscussions(MergeRequestSnapshot snapshot)
    {
        if (snapshot.Unavailable.Contains(MergeRequestSnapshotReader.DiscussionsName))
        {
            return "Not available";
        }

        return snapshot.DiscussionsMustBeResolved
            ? $"{snapshot.OpenDiscussions}, all must be resolved before the merge"
            : $"{snapshot.OpenDiscussions}";
    }

    private string DescribeMergeStatus(string status) => MergeStatusRules.TryGet(status, out string? meaning, out _)
        ? meaning
        : $"Unrecognized: {text.Inline(status)}";

    private static IEnumerable<Finding> Sort(IEnumerable<Finding> items) =>
        items.OrderBy(finding => finding.Priority)
            .ThenBy(finding => finding.Location.Path, StringComparer.Ordinal)
            .ThenBy(finding => finding.Location.StartLine)
            .ThenBy(finding => finding.IssueId, StringComparer.Ordinal);

    private static void AppendOmitted(MarkdownBuilder page, int count)
    {
        if (count > MaximumRows)
        {
            page.Block($"{count - MaximumRows} more rows are not shown.");
        }
    }
}
