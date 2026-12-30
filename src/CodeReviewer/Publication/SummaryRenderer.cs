namespace CodeReviewer.Publication;

/// <summary>
/// Renders a single verdict line when no findings remain. Open findings add a table and expandable details.
/// It never shows the time of a refresh, so unchanged data gives identical text and the note is not edited.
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
        page.Heading(3, "Code Review");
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
        ReviewOutcome[] shown = model.Full is null ? [.. model.Later] : [.. model.Later, model.Full];
        List<Entry> current = CollectCurrent(model, shown);
        Finding[] earlier = FindEarlier(model, shown);

        if (current.Count == 0 && earlier.Length == 0 && shown.Length > 0)
        {
            AppendCleanResult(page, model, shown[0]);
            return;
        }

        AppendVerdict(page, model, [.. current.Select(entry => entry.Finding)], earlier.Length);
        AppendLastRun(page, model);
        foreach (ReviewOutcome outcome in model.Later)
        {
            page.Block(DescribeLater(model, outcome));
        }

        AppendTable(page, model.Links, current);
        if (DescribeMetadataProblem(model) is { } problem)
        {
            page.Block(problem);
        }

        page.Details("Details", content =>
        {
            AppendOtherFindings(content, model, shown, earlier);
            AppendTexts(content, page.Length, model.Links, current);
            AppendMetadata(content, model);
            foreach (ReviewOutcome outcome in shown)
            {
                AppendReview(content, model, outcome);
            }
        });
    }

    private void AppendCleanResult(MarkdownBuilder page, SummaryModel model, ReviewOutcome latest)
    {
        string verdict = DescribeVerdict(model);
        if (model.Recommendation.Kind == RecommendationKind.Ready
            && (model.Approval.Invalidated || latest.State != JobState.Completed || !latest.PublicationCompleted))
        {
            verdict = "Not confirmed as mergeable";
        }

        string status = model.ApprovalStatus;
        if (!model.Snapshot.IsOpen)
        {
            status = string.Empty;
        }
        else if (model.Snapshot.Revision is { } revision && revision != latest.Revision
            && !status.StartsWith("Withdrawal", StringComparison.Ordinal))
        {
            status = "Review outdated";
        }

        string suffix = status.Length == 0 ? string.Empty : $" · {text.Inline(status, 120)}";
        bool showsMerge = !model.Snapshot.IsOpen || status == ApprovalPublisher.ApprovedStatus;
        if (showsMerge && model.Merge is { } merge)
        {
            // The whole text is the link, so a comment behind a hold is one click away.
            suffix += $" · {GitLabLinks.Format(text.Inline(merge.Text), merge.NoteId is long note ? model.Links.Note(note) : null)}";
        }

        page.Block($"**{verdict}** · {model.Links.FormatCommit(latest.Revision.HeadSha)} · 0 open findings{suffix}");
    }

    /// <summary>
    /// Open findings of the shown results, each once and with the location that the newest result gave it. A recheck can
    /// leave a finding open without listing it among its findings.
    /// </summary>
    private static List<Entry> CollectCurrent(SummaryModel model, IReadOnlyList<ReviewOutcome> shown)
    {
        IEnumerable<Entry> listed = shown.SelectMany(outcome =>
            outcome.Findings.Select(finding => new Entry(model.WithLatestStatus(finding), outcome.Revision)));
        IEnumerable<Entry> rechecked = shown
            .SelectMany(outcome => outcome.Rechecks)
            .Where(result => model.Findings.ContainsKey(result.IssueId))
            .Select(result => new Entry(model.Findings[result.IssueId], null));
        return
        [
            .. Sort(listed.Concat(rechecked)
                .DistinctBy(entry => entry.Finding.IssueId)
                .Where(entry => IsOpen(entry.Finding)))
        ];
    }

    /// <summary>Open findings that none of the shown results mentions and whose threads no person resolved.</summary>
    private static Finding[] FindEarlier(SummaryModel model, IReadOnlyList<ReviewOutcome> shown) =>
    [
        .. model.Findings.Values.Where(finding =>
            IsOpen(finding)
            && !shown.Any(outcome => FindingEvidence.Mentions(outcome, finding.IssueId))
            && !model.ResolvedEarlierIssueIds.Contains(finding.IssueId))
    ];

    private static bool IsOpen(Finding finding) => finding.Status is FindingStatus.Open or FindingStatus.Uncertain;

    /// <summary>The first line answers whether the merge request can be merged. All reasons against it follow.</summary>
    private void AppendVerdict(MarkdownBuilder page, SummaryModel model, IReadOnlyList<Finding> current, int earlier)
    {
        List<string> parts = [$"**{DescribeVerdict(model)}**"];
        if (model.Full is not null || model.Later.Count > 0)
        {
            parts.Add(CountFindings(current));
            if (model.ApprovalStatus.StartsWith("Withdrawal", StringComparison.Ordinal)
                || model.ApprovalStatus == "Approval withdrawn")
            {
                parts.Add(text.Inline(model.ApprovalStatus));
            }
        }

        if (earlier > 0)
        {
            parts.Add($"{earlier} earlier still open");
        }

        if (model.Full is { } full)
        {
            parts.Add($"{full.Coverage.ReviewedFiles} of {full.Coverage.EligibleFiles} files");
            if (DescribeGap(full) is { } gap)
            {
                parts.Add(gap);
            }

            parts.Add(DescribeCommit(model, full));
        }

        page.Block(string.Join(" · ", parts));
        if (model.Snapshot.IsOpen && model.Recommendation.Kind != RecommendationKind.Ready)
        {
            page.List(model.Recommendation.Reasons.Select(reason => text.Inline(reason.Text, 1000)));
        }
    }

    private string DescribeVerdict(SummaryModel model)
    {
        if (!model.Snapshot.IsOpen)
        {
            string state = text.Inline(model.Snapshot.State);
            return state.Length == 0 ? "Not open" : char.ToUpperInvariant(state[0]) + state[1..];
        }

        return model.Recommendation.Kind switch
        {
            RecommendationKind.Ready => "Mergeable",
            RecommendationKind.Blocked => "Not mergeable",
            RecommendationKind.Pending => "Not mergeable yet",
            _ => "Not confirmed as mergeable"
        };
    }

    /// <summary>For example "3 findings (1 P1 blocking, 2 P3)".</summary>
    private static string CountFindings(IReadOnlyList<Finding> open)
    {
        if (open.Count == 0)
        {
            return "no open findings";
        }

        IEnumerable<string> groups = open
            .GroupBy(finding => (finding.Priority, Blocking: FindingEvidence.IsBlocking(finding)))
            .OrderBy(group => group.Key.Priority)
            .ThenByDescending(group => group.Key.Blocking)
            .Select(group => $"{group.Count()} {group.Key.Priority}{(group.Key.Blocking ? " blocking" : string.Empty)}");
        return $"{open.Count} {(open.Count == 1 ? "finding" : "findings")} ({string.Join(", ", groups)})";
    }

    /// <summary>Null for a complete and published review.</summary>
    private static string? DescribeGap(ReviewOutcome outcome) => outcome switch
    {
        { State: not JobState.Completed } => "partial review",
        { PublicationCompleted: false } => "not completely published",
        _ => null
    };

    private static string DescribeCommit(SummaryModel model, ReviewOutcome outcome)
    {
        string commit = model.Links.FormatCommit(outcome.Revision.HeadSha);
        if (model.Snapshot.Revision is not { } current || current == outcome.Revision)
        {
            return commit;
        }

        return current.HeadSha == outcome.Revision.HeadSha
            ? $"{commit} (outdated: the diff changed)"
            : $"{commit} (outdated, now at {model.Links.FormatCommit(current.HeadSha)})";
    }

    /// <summary>The reasons already say when a full review is missing. This line adds why the last run ended.</summary>
    private void AppendLastRun(MarkdownBuilder page, SummaryModel model)
    {
        if (model.LastUnsuccessfulJob is not { } ended)
        {
            return;
        }

        string detail = text.Inline(ended.Detail, 500);
        page.Block(
            $"**Last run:** {DescribeJob(ended)} {ReviewLabels.Ended(ended.State)}."
            + (detail.Length > 0 ? $" {detail}" : string.Empty));
    }

    private string DescribeJob(ReviewJob job)
    {
        ReviewScopeKind scope = ReviewLabels.Scope(job);
        string focus = scope == ReviewScopeKind.Focused ? text.Inline(job.Request.Scope.Focus) : string.Empty;
        return $"{ReviewLabels.Depth(job.Request.Depth)} review, scope: {ReviewLabels.Scope(scope).ToLowerInvariant()}"
            + (focus.Length > 0 ? $" ({focus})" : string.Empty);
    }

    /// <summary>One line for a result that is newer than the full review.</summary>
    private static string DescribeLater(SummaryModel model, ReviewOutcome outcome)
    {
        string result = outcome.EffectiveScope == ReviewScopeKind.Recheck
            ? string.Join(", ", outcome.Rechecks
                .GroupBy(recheck => recheck.Verdict)
                .OrderBy(group => group.Key)
                .Select(group => $"{group.Count()} {ReviewLabels.Verdict(group.Key).ToLowerInvariant()}"))
            : CountFindings([.. outcome.Findings.Select(model.WithLatestStatus).Where(IsOpen)]);
        string gap = DescribeGap(outcome) is { } problem ? $" · {problem}" : string.Empty;
        return $"**{DescribeTitle(outcome, isLater: true)}** at {DescribeCommit(model, outcome)}: {result}{gap}";
    }

    private static string DescribeTitle(ReviewOutcome outcome, bool isLater) => outcome.EffectiveScope switch
    {
        ReviewScopeKind.Full => isLater ? "Later full review" : "Full review",
        ReviewScopeKind.Focused => "Focused review",
        ReviewScopeKind.Incremental => "Incremental review",
        _ => "Recheck"
    };

    private void AppendTable(MarkdownBuilder page, GitLabLinks links, IReadOnlyList<Entry> entries)
    {
        if (entries.Count == 0)
        {
            return;
        }

        // The status needs a column only when a finding is not simply open.
        bool showStatus = entries.Any(entry => entry.Finding.Status != FindingStatus.Open);
        List<string> headers = ["Priority", "Finding", "Location"];
        if (showStatus)
        {
            headers.Add("Status");
        }

        page.Table(headers, entries.Take(MaximumRows).Select(entry => CreateRow(entry, links, showStatus)));
        AppendOmitted(page, entries.Count);
    }

    private string[] CreateRow(Entry entry, GitLabLinks links, bool showStatus)
    {
        Finding finding = entry.Finding;
        List<string> cells =
        [
            FindingEvidence.IsBlocking(finding) ? $"**{finding.Priority} blocking**" : $"{finding.Priority}",
            FormatTitle(finding, links),
            FormatLocation(finding, entry.Revision, links)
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

    /// <summary>Findings that the visible table leaves out, separated by what they mean for the verdict.</summary>
    private void AppendOtherFindings(
        MarkdownBuilder content,
        SummaryModel model,
        IReadOnlyList<ReviewOutcome> shown,
        IReadOnlyList<Finding> earlier)
    {
        AppendGroup(content, model.Links, "**Earlier findings that are still open**", earlier);
        AppendGroup(
            content,
            model.Links,
            "**Earlier findings resolved by a person** (not rechecked, no effect on the verdict)",
            [.. model.ResolvedEarlierIssueIds.Select(id => model.Findings[id])]);
        AppendGroup(
            content,
            model.Links,
            "**No longer open**",
            [
                .. shown.SelectMany(outcome => outcome.Findings)
                    .Select(model.WithLatestStatus)
                    .Where(finding => !IsOpen(finding))
                    .DistinctBy(finding => finding.IssueId)
            ]);
    }

    private void AppendGroup(MarkdownBuilder content, GitLabLinks links, string title, IReadOnlyList<Finding> items)
    {
        if (items.Count > 0)
        {
            content.Block(title);
            AppendTable(content, links, [.. Sort(items.Select(finding => new Entry(finding, null)))]);
        }
    }

    /// <summary>
    /// A finding without a comment of its own is described here. That happens for advisory findings when the project
    /// requires every thread to be resolved, so that optional feedback cannot block a merge.
    /// </summary>
    private void AppendTexts(MarkdownBuilder content, int pageLength, GitLabLinks links, IReadOnlyList<Entry> current)
    {
        Entry[] withoutComment =
            [.. current.Where(entry => entry.Finding is { NoteId: null, Status: FindingStatus.Open } && entry.Revision is not null)];
        if (withoutComment.Length == 0)
        {
            return;
        }

        content.Block("**Findings without a comment of their own**");
        for (int index = 0; index < withoutComment.Length; index++)
        {
            if (pageLength + content.Length > DetailBudget)
            {
                content.Block($"{withoutComment.Length - index} more findings are listed only in the table.");
                return;
            }

            (Finding finding, RevisionIdentity? revision) = withoutComment[index];
            bool linkLocation = finding.Location.Side == DiffSide.New || finding.LastSeenHeadSha == revision!.HeadSha;
            RevisionIdentity locationRevision = revision! with { HeadSha = finding.LastSeenHeadSha };
            content.Block(findings.RenderWithLocation(finding, locationRevision, links, DetailFieldLength, linkLocation));
        }
    }

    /// <summary>Null unless the title or the description needs a correction.</summary>
    private static string? DescribeMetadataProblem(SummaryModel model)
    {
        if (model.Metadata is not { } outcome)
        {
            return null;
        }

        string? fields = (outcome.Metadata.TitleAccurate, outcome.Metadata.DescriptionAccurate) switch
        {
            (false, false) => "The title and description need an update",
            (false, _) => "The title needs an update",
            (_, false) => "The description needs an update",
            _ => null
        };
        string commit = model.Full?.Revision.HeadSha == outcome.Revision.HeadSha
            ? string.Empty
            : $" (checked at {model.Links.FormatCommit(outcome.Revision.HeadSha)})";
        return fields is null ? null : $"**{fields}**{commit}. The reason is in the details.";
    }

    private void AppendMetadata(MarkdownBuilder content, SummaryModel model)
    {
        if (DescribeMetadataProblem(model) is null || model.Metadata?.Metadata is not { } metadata)
        {
            return;
        }

        content.Block($"**Title and description:** {text.Inline(metadata.Evidence, 600)}");
        if (metadata.TitleAccurate == false && !string.IsNullOrWhiteSpace(metadata.ProposedTitle))
        {
            content.Block($"**Suggested title:** {text.Inline(metadata.ProposedTitle)}");
        }

        if (metadata.DescriptionAccurate == false && !string.IsNullOrWhiteSpace(metadata.ProposedDescription))
        {
            content.Block("**Suggested description:**");
            content.Block(text.Code(metadata.ProposedDescription, "markdown"));
        }
    }

    private void AppendReview(MarkdownBuilder content, SummaryModel model, ReviewOutcome outcome)
    {
        content.Heading(4, DescribeTitle(outcome, isLater: outcome != model.Full));
        content.Block($"{ReviewLabels.Depth(outcome.Depth)}, scope: {DescribeScope(outcome)}.");
        content.List("Why the result is partial:", outcome.IncompleteReasons, MaximumReasons, reason => text.Inline(reason, 500));
        AppendRechecks(content, model, outcome);
        AppendQuestions(content, model, outcome);
        coverage.Append(content, outcome);
    }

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

    private void AppendRechecks(MarkdownBuilder content, SummaryModel model, ReviewOutcome outcome)
    {
        if (outcome.Rechecks.Count == 0)
        {
            return;
        }

        content.Table(
            ["Finding", "Result", "Evidence"],
            outcome.Rechecks.OrderBy(result => result.IssueId, StringComparer.Ordinal).Take(MaximumRows).Select(result => new[]
            {
                model.Findings.TryGetValue(result.IssueId, out Finding? finding)
                    ? FormatTitle(finding, model.Links)
                    : text.Inline(result.IssueId),
                ReviewLabels.Verdict(result.Verdict),
                text.Inline(result.Evidence, 200)
            }));
        AppendOmitted(content, outcome.Rechecks.Count);
    }

    /// <summary>A question that only repeats an earlier finding is left out, because the findings above include it.</summary>
    private void AppendQuestions(MarkdownBuilder content, SummaryModel model, ReviewOutcome outcome)
    {
        UncertainItem[] items =
        [
            .. outcome.Uncertainties
                .Where(item => !model.Findings.Keys.Any(id => item.Title.StartsWith($"{id}: ", StringComparison.OrdinalIgnoreCase)))
                .OrderBy(item => item.Priority)
        ];
        content.List(
            "**Open questions** (not confirmed defects)",
            items,
            MaximumQuestions,
            item => DescribeQuestion(item, outcome.Revision, model.Links));
    }

    private string DescribeQuestion(UncertainItem item, RevisionIdentity revision, GitLabLinks links)
    {
        string location = item.Location is null
            ? string.Empty
            : $" ({findings.FormatLocation(item.Location, revision, links)})";
        string effect = item.PotentialBlocker ? ", potential blocker" : string.Empty;
        return $"{item.Priority}{effect}: **{text.Inline(item.Title)}**{location} {text.Inline(item.Reason, 1500)}";
    }

    private static IEnumerable<Entry> Sort(IEnumerable<Entry> entries) =>
        entries.OrderBy(entry => entry.Finding.Priority)
            .ThenBy(entry => entry.Finding.Location.Path, StringComparer.Ordinal)
            .ThenBy(entry => entry.Finding.Location.StartLine)
            .ThenBy(entry => entry.Finding.IssueId, StringComparer.Ordinal);

    private static void AppendOmitted(MarkdownBuilder page, int count)
    {
        if (count > MaximumRows)
        {
            page.Block($"{count - MaximumRows} more rows are not shown.");
        }
    }

    /// <summary>A finding with the revision of the result that lists it. Null when only its own commit is known.</summary>
    private sealed record Entry(Finding Finding, RevisionIdentity? Revision);
}
