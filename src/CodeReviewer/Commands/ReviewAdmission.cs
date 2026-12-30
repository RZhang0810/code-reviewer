using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;
using CodeReviewer.Recovery;
using CodeReviewer.Review;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Applies the admission rules to a review request in their documented order: take the slot, load the revision and the
/// history, skip a repeat, stop on open discussions after a change, schedule, and announce.
/// </summary>
internal sealed class ReviewAdmission(
    IJobStore jobs,
    IReviewStore reviews,
    IPublicationStore publications,
    IRevisionReader revisions,
    IReviewPublisher publisher,
    ReviewAnnouncer announcer,
    ReviewerSettings settings,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<ReviewAdmission> logger)
{
    private const int HistoryLimit = 100;
    private const int MaxListedDiscussions = 20;

    /// <summary>Handles an authorized review request and returns a short local result.</summary>
    public async Task<string> AdmitAsync(
        CommandContext context,
        ReviewRequest request,
        CancellationToken cancellationToken)
    {
        if (!context.MergeRequest.IsOpen)
        {
            await ReplyAsync(context, "not-open", ReplyText.NotOpen, cancellationToken);
            return "Declined: the merge request is not open.";
        }

        // This read does not depend on the slot. Doing it first means that a GitLab failure here holds nothing.
        IReadOnlyList<GitLabDiscussion> discussions =
            await context.Client.ListDiscussionsAsync(context.Key.Iid, cancellationToken);
        string discussionId = context.FindDiscussion(discussions).Id;
        NewReviewJob job = new(
            context.Key,
            context.Note.Id,
            discussionId,
            context.Author.Id,
            context.Author.Username,
            request);

        SlotResult slot = await jobs.TryAcquireSlotAsync(job, cancellationToken);
        if (slot.Acquired)
        {
            return await RunRulesAsync(context, request, discussions, slot.Job, cancellationToken);
        }

        return slot.Job.NoteId == context.Note.Id
            ? await RepeatAsync(context, request, discussions, slot.Job, cancellationToken)
            : await ReportBusyAsync(context, slot.Job, cancellationToken);
    }

    /// <summary>Continues a command whose job was accepted earlier, for example after a restart.</summary>
    public async Task<string> ResumeAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken)
    {
        if (job.IsActive)
        {
            await announcer.AnnounceAsync(project, job.Id, cancellationToken);
        }

        return $"Already accepted as review {job.Id:N}.";
    }

    private async Task<string> RunRulesAsync(
        CommandContext context,
        ReviewRequest request,
        IReadOnlyList<GitLabDiscussion> discussions,
        ReviewJob job,
        CancellationToken cancellationToken)
    {
        AdmissionDecision decision;
        try
        {
            decision = await DecideAsync(context, request, discussions, job.Id, cancellationToken);
            if (decision.Accepted)
            {
                DateTimeOffset deadline = JobDeadline.From(time.GetUtcNow(), request.Depth, settings.Limits);
                await jobs.ScheduleAsync(job.Id, deadline, cancellationToken);
            }
            else
            {
                await jobs.DeclineAsync(job.Id, decision.Reason, cancellationToken);
            }
        }
        catch
        {
            // A replay can take the slot again. A schedule or decline that already committed survives this cleanup.
            await ReleaseSlotAsync(job);
            throw;
        }

        if (!decision.Accepted)
        {
            await ReplyAsync(context, decision.Purpose, decision.Reply, cancellationToken);
            return $"Declined: {decision.Reason}";
        }

        await announcer.AnnounceAsync(context.Project, job.Id, cancellationToken);
        string sessions = request.Fresh ? "new" : "existing";
        return $"Scheduled a review. Depth {request.Depth}, scope {request.Scope.Kind}, {sessions} sessions.";
    }

    /// <summary>
    /// Handles a command that already has a finished or declined job. A declined one can still lack its reply, because
    /// the reply is sent after the slot is released. Even if the rules now allow a review, the decline is final.
    /// </summary>
    private async Task<string> RepeatAsync(
        CommandContext context,
        ReviewRequest request,
        IReadOnlyList<GitLabDiscussion> discussions,
        ReviewJob job,
        CancellationToken cancellationToken)
    {
        if (job.State != JobState.Declined)
        {
            return await ResumeAsync(context.Project, job, cancellationToken);
        }

        AdmissionDecision decision = await DecideAsync(context, request, discussions, job.Id, cancellationToken);
        if (decision.Accepted)
        {
            decision = AdmissionDecision.Decline(
                "interrupted",
                "an earlier attempt was interrupted.",
                "I could not start this review because of a temporary problem. Please post the command again.");
        }

        await ReplyAsync(context, decision.Purpose, decision.Reply, cancellationToken);
        return $"Declined: {decision.Reason}";
    }

    private async Task<string> ReportBusyAsync(
        CommandContext context,
        ReviewJob active,
        CancellationToken cancellationToken)
    {
        // Review requests remain ordered even when questions run alongside them. An earlier admission was interrupted.
        if (active.State == JobState.Admitting)
        {
            throw new CommandNotReadyException("An interrupted command still holds the review slot.");
        }

        string reply =
            $"A review is already in progress: {ReplyText.Describe(active.Request)}. I did not start another one. "
            + $"{ReplyText.Command(context.Project, "status")} shows its progress, and "
            + $"{ReplyText.Command(context.Project, "cancel")} stops it.";
        await ReplyAsync(context, "busy", reply, cancellationToken);
        return "Declined: another review is active.";
    }

    private async Task<AdmissionDecision> DecideAsync(
        CommandContext context,
        ReviewRequest request,
        IReadOnlyList<GitLabDiscussion> discussions,
        Guid jobId,
        CancellationToken cancellationToken)
    {
        (GitLabMergeRequest mergeRequest, RevisionIdentity? revision) =
            await revisions.ReadAsync(context.Project, context.Key.Iid, cancellationToken);
        if (!mergeRequest.IsOpen)
        {
            return AdmissionDecision.Decline("not-open", "the merge request is not open.", ReplyText.NotOpen);
        }

        IReadOnlyList<Finding> findings = await reviews.ListFindingsAsync(context.Key, cancellationToken);
        if (request.Scope.Kind == ReviewScopeKind.Recheck)
        {
            return findings.Count > 0 ? AdmissionDecision.Accept : NothingToRecheck(context.Project);
        }

        if (request.Fresh)
        {
            return AdmissionDecision.Accept;
        }

        IReadOnlyList<ReviewOutcome> outcomes =
            await reviews.ListOutcomesAsync(context.Key, HistoryLimit, cancellationToken);
        List<ReviewOutcome> eligible = outcomes.Where(RepeatPolicy.IsEligible).ToList();
        if (eligible.Count == 0)
        {
            return AdmissionDecision.Accept;
        }

        // GitLab gives no exact identity while it computes a new diff, so an unknown revision counts as a change.
        ReviewOutcome? covering = revision is null
            ? null
            : eligible.FirstOrDefault(outcome => RepeatPolicy.Covers(outcome, revision, request));
        if (covering is not null)
        {
            return await SkipRepeatAsync(context, covering, cancellationToken);
        }

        // An upgrade in depth or scope on the same revision continues. So does a review after a recheck of this
        // revision, because the recheck already looked at the open discussions.
        if (eligible.Any(outcome => outcome.Revision == revision))
        {
            return AdmissionDecision.Accept;
        }

        IReadOnlyList<ReviewJob> history = await jobs.ListAsync(context.Key, HistoryLimit, cancellationToken);
        return RepeatPolicy.IsRetryOfIncompleteWork(history, jobId)
            ? AdmissionDecision.Accept
            : CheckOpenDiscussions(context, findings, discussions);
    }

    private static AdmissionDecision NothingToRecheck(ProjectContext project) => AdmissionDecision.Decline(
        "no-findings",
        "there are no findings to recheck.",
        $"I have no earlier findings to recheck here. {ReplyText.Command(project, "review")} starts a review.");

    private async Task<AdmissionDecision> SkipRepeatAsync(
        CommandContext context,
        ReviewOutcome covering,
        CancellationToken cancellationToken)
    {
        string? summary = await MergeRequestLinks.FindSummaryAsync(
            publications,
            context.Key,
            context.MergeRequest,
            cancellationToken);
        string result = summary is null ? string.Empty : $" The result is in the {summary}.";
        ReviewScope scope = new(covering.EffectiveScope, covering.RequestedScope.Focus);
        ReviewRequest completed = new(covering.Depth, scope);
        string reply =
            $"Nothing changed since the completed {ReplyText.Describe(completed)} of commit "
            + $"{GitLabMarkdown.InlineCode(covering.Revision.ShortHead)}, so I did not start another one.{result} "
            + $"{ReplyText.Command(context.Project, "fresh")} reviews it again in new sessions.";
        return AdmissionDecision.Decline("no-change", "a completed review already covers this revision.", reply);
    }

    /// <summary>
    /// Only discussions that this reviewer recorded for a finding count, and only while GitLab shows them as unresolved
    /// and started by the bot. Threads of people and of the old reviewer have no such record.
    /// </summary>
    private static AdmissionDecision CheckOpenDiscussions(
        CommandContext context,
        IReadOnlyList<Finding> findings,
        IReadOnlyList<GitLabDiscussion> discussions)
    {
        List<(Finding Finding, GitLabDiscussion Discussion)> unresolved = findings
            .Join(
                discussions.Where(discussion => IsOpenBotDiscussion(context.Project, discussion)),
                finding => finding.DiscussionId,
                discussion => discussion.Id,
                (finding, discussion) => (finding, discussion))
            .DistinctBy(pair => pair.discussion.Id)
            .OrderBy(pair => pair.finding.Priority)
            .ToList();
        if (unresolved.Count == 0)
        {
            return AdmissionDecision.Accept;
        }

        IEnumerable<string> links = unresolved.Take(MaxListedDiscussions).Select(pair =>
        {
            string label = $"{pair.Finding.Priority}: {GitLabMarkdown.EscapeLine(pair.Finding.Title, 200)}";
            return "- " + MergeRequestLinks.ToNote(context.MergeRequest, pair.Discussion.Notes[0].Id, label);
        });
        string more = unresolved.Count > MaxListedDiscussions
            ? $"\n- and {unresolved.Count - MaxListedDiscussions} more"
            : string.Empty;
        string recheck = ReplyText.Command(context.Project, "recheck");
        string reply =
            $"""
            The merge request changed since my last review, but these discussions from it are still open:

            {string.Join('\n', links)}{more}

            {recheck} checks them against the current commit, even while they are open.
            You can also resolve them and ask for the review again.
            """;
        return AdmissionDecision.Decline("open-discussions", "earlier discussions are still open.", reply);
    }

    private static bool IsOpenBotDiscussion(ProjectContext project, GitLabDiscussion discussion) =>
        discussion.IsUnresolved && discussion.Notes[0].Author?.Id == project.Bot.UserId;

    private async Task ReleaseSlotAsync(ReviewJob job)
    {
        try
        {
            await jobs.ReleaseAdmissionAsync(job.Id, CancellationToken.None);
        }
        catch (Exception exception)
        {
            // The original error matters more, so it stays the one that is thrown.
            logger.LogError(
                "{MergeRequest}: the review slot could not be released: {Problem}",
                job.MergeRequest,
                redactor.Summarize(exception.Message));
        }
    }

    private Task ReplyAsync(
        CommandContext context,
        string purpose,
        string markdown,
        CancellationToken cancellationToken) =>
        publisher.ReplyAsync(
            context.Project,
            new CommandReply(context.Key, context.Note.Id, purpose, null, markdown),
            cancellationToken);
}
