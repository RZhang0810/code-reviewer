using System.Collections.Concurrent;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Merging;
using CodeReviewer.Persistence;

namespace CodeReviewer.Publication;

/// <summary>
/// Maintains the single Code Review note of a merge request. Reading, rendering and writing happen under one lock, so
/// an older state can never overwrite a newer one.
/// </summary>
internal sealed class SummaryPublisher(
    IGitLabClientFactory clients,
    IPublicationStore publications,
    IReviewStore reviews,
    IJobStore jobs,
    ITrackingStore tracking,
    MergeRequestSnapshotReader snapshots,
    ApprovalPublisher approvals,
    ApprovalStore approvalStore,
    MergeStatusBoard merges,
    MergeQueue mergeQueue,
    SummaryRenderer renderer,
    NoteDelivery delivery,
    MergeRequestLocks locks,
    ReviewerSettings settings,
    TimeProvider time)
{
    private const string Key = "summary";
    private const int InitialOutcomeLimit = 50;
    private const int MaximumJobs = 20;
    private const int MaximumLaterResults = 5;

    /// <summary>
    /// The last job whose final result this process published. The job is still running for a moment after that, and a
    /// refresh in between must not show it as unfinished again.
    /// </summary>
    private readonly ConcurrentDictionary<MergeRequestKey, Guid> _published = new();

    public async Task PublishProgressAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken)
    {
        using IDisposable writing = await locks.AcquireAsync(job.MergeRequest, cancellationToken);
        MergeRequestFacts facts = await ReadFactsAsync(project, job.MergeRequest, cancellationToken);
        SummaryModel model = await LoadAsync(project, job.MergeRequest, facts, job, null, cancellationToken);
        await DeliverAsync(project, job.MergeRequest, model, cancellationToken);
    }

    /// <summary>
    /// Reads what decides about a merge, without writing to GitLab. The caller holds the lock of the merge request.
    /// </summary>
    public async Task<MergeInput> ReadMergeInputAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken)
    {
        MergeRequestFacts facts = await ReadFactsAsync(project, mergeRequest, cancellationToken);
        SummaryModel model = await LoadAsync(project, mergeRequest, facts, null, null, cancellationToken);
        ApprovalRecord? approval = await approvalStore.GetAsync(mergeRequest, project.Bot.UserId, cancellationToken);
        return new MergeInput(facts, model.Approval, approval, model.ActiveJob);
    }

    /// <summary>Does nothing when no summary was ever attempted for the merge request.</summary>
    /// <param name="considerMerge">False when the merge itself asks for the refresh, which would never end otherwise.</param>
    public async Task RefreshAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken,
        bool considerMerge = true)
    {
        using IDisposable writing = await locks.AcquireAsync(mergeRequest, cancellationToken);
        PublicationIntent? intent = await publications.GetAsync(mergeRequest, Key, cancellationToken);
        if (intent is null || (intent.NoteId is null && intent.Attempts == 0))
        {
            return;
        }

        MergeRequestFacts facts = await ReadFactsAsync(project, mergeRequest, cancellationToken);
        SummaryModel model = await LoadAsync(project, mergeRequest, facts, null, null, cancellationToken);
        (string status, bool refresh) = await approvals.ReconcileAsync(
            project, mergeRequest, facts, model.Approval, cancellationToken);
        if (refresh)
        {
            // An approval can change both the merge status and the remaining approval count.
            RevisionIdentity? previous = facts.Snapshot.Revision;
            facts = await ReadFactsAsync(project, mergeRequest, cancellationToken);
            model = await LoadAsync(project, mergeRequest, facts, null, null, cancellationToken);
            if (previous != facts.Snapshot.Revision || !facts.Snapshot.IsOpen)
            {
                status = model.ApprovalStatus;
                if (facts.Snapshot.IsOpen && facts.ApprovedByBot == true)
                {
                    // A push can follow an accepted approval before we read its result.
                    (status, _) = await approvals.ReconcileAsync(project, mergeRequest, facts, model.Approval, cancellationToken);
                }
            }
        }

        await DeliverAsync(project, mergeRequest, model with { ApprovalStatus = status }, cancellationToken);
        if (considerMerge && project.Settings.AutoMerge && status == ApprovalPublisher.ApprovedStatus)
        {
            mergeQueue.Add(mergeRequest);
        }
    }

    /// <summary>Publishes a final result after it confirmed that the reviewed revision is still current.</summary>
    public async Task PublishOutcomeAsync(
        ProjectContext project,
        ReviewOutcome outcome,
        CancellationToken cancellationToken)
    {
        MergeRequestKey mergeRequest = outcome.MergeRequest;
        using IDisposable writing = await locks.AcquireAsync(mergeRequest, cancellationToken);
        MergeRequestFacts facts = await ReadFactsAsync(project, mergeRequest, cancellationToken);
        RevisionGuard.EnsureCurrent(facts.MergeRequest, facts.Snapshot.Revision, outcome.Revision);
        SummaryModel model = await LoadAsync(project, mergeRequest, facts, null, outcome, cancellationToken);
        await DeliverAsync(project, mergeRequest, model, cancellationToken);
        _published[mergeRequest] = outcome.JobId;
    }

    private async Task<MergeRequestFacts> ReadFactsAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken)
    {
        MergeRequestFacts facts = await snapshots.ReadFactsAsync(project, mergeRequest.Iid, cancellationToken);
        await tracking.SetSnapshotAsync(mergeRequest, facts.Snapshot, facts.MergeRequest.UpdatedAt, cancellationToken);
        return facts;
    }

    private async Task<SummaryModel> LoadAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        MergeRequestFacts facts,
        ReviewJob? progress,
        ReviewOutcome? final,
        CancellationToken cancellationToken)
    {
        Guid published = final?.JobId ?? _published.GetValueOrDefault(mergeRequest);
        IReadOnlyList<ReviewOutcome> outcomes =
            await LoadOutcomesAsync(mergeRequest, facts.Snapshot.Revision, published, cancellationToken);
        IReadOnlyList<Finding> findings = LoadLatestFindings(
            await reviews.ListFindingsAsync(mergeRequest, cancellationToken),
            outcomes);
        HashSet<string> resolved = FindResolvedEarlierIssues(facts, outcomes, findings);
        IReadOnlyList<ReviewJob> recent = await jobs.ListAsync(mergeRequest, MaximumJobs, cancellationToken);
        ReviewJob? active = FindActive(recent, job => IsPublished(job, outcomes, published), progress);
        ReviewJob? unsuccessful = active is null ? FindUnsuccessful(recent) : null;
        ReviewOutcome? full = ChooseFullReview(outcomes, facts.Snapshot.Revision);
        RecommendationInput input = new()
        {
            Snapshot = facts.Snapshot,
            CiPolicy = ChooseCiPolicy(project, facts.Settings),
            Outcomes = outcomes,
            Findings = findings,
            ActiveJob = active,
            LastUnsuccessfulJob = unsuccessful
        };
        ApprovalDecision approval = ApprovalDecision.Evaluate(input);

        return new SummaryModel
        {
            Links = new GitLabLinks(project, mergeRequest.Iid),
            Snapshot = facts.Snapshot,
            Approval = approval,
            ApprovalStatus = project.Settings.AutoApprove
                ? approval.Hold ?? "Approval pending"
                : "Automatic approval disabled",
            Merge = DescribeMerge(project, mergeRequest, facts),
            Recommendation = RecommendationPolicy.Evaluate(input with
            {
                Findings = [.. findings.Where(finding => !resolved.Contains(finding.IssueId))]
            }),
            Full = full,
            Later = [.. outcomes.TakeWhile(outcome => outcome != full).Take(MaximumLaterResults)],
            Findings = findings.ToDictionary(finding => finding.IssueId),
            ResolvedEarlierIssueIds = resolved,
            Metadata = outcomes.FirstOrDefault(outcome =>
                outcome.Metadata.TitleAccurate is not null || outcome.Metadata.DescriptionAccurate is not null),
            ActiveJob = active,
            FinishedReviewers = active is null ? 0 : (await reviews.ListReviewersAsync(active.Id, cancellationToken)).Count,
            Reviewers = settings.Models.Reviewers.Count,
            ActiveMinutes = active is null
                ? 0
                : Math.Max(0, (int)(time.GetUtcNow() - (active.StartedAt ?? active.CreatedAt)).TotalMinutes),
            LastUnsuccessfulJob = unsuccessful
        };
    }

    /// <summary>GitLab itself says who merged, so this stays true after a restart or a lost response.</summary>
    private MergeStatus? DescribeMerge(ProjectContext project, MergeRequestKey mergeRequest, MergeRequestFacts facts)
    {
        if (!facts.Snapshot.IsOpen)
        {
            return facts.MergeRequest.MergeUser?.Id == project.Bot.UserId ? new MergeStatus("merged by this bot") : null;
        }

        return project.Settings.AutoMerge ? merges.Find(mergeRequest, facts.Snapshot.Revision) : null;
    }

    /// <summary>
    /// Returns saved outcomes, newest first. An outcome counts as published as soon as its text is about to become
    /// visible, because a completed outcome already means that all findings were published before.
    /// </summary>
    private async Task<IReadOnlyList<ReviewOutcome>> LoadOutcomesAsync(
        MergeRequestKey mergeRequest,
        RevisionIdentity? current,
        Guid published,
        CancellationToken cancellationToken)
    {
        int limit = InitialOutcomeLimit;
        IReadOnlyList<ReviewOutcome> outcomes = await reviews.ListOutcomesAsync(mergeRequest, limit, cancellationToken);

        // Cutting off the current diff's history could hide a confirmation or the full review that covers it.
        while (outcomes.Count == limit && outcomes[^1].Revision.DiffVersionId == current?.DiffVersionId)
        {
            limit = checked(limit * 2);
            outcomes = await reviews.ListOutcomesAsync(mergeRequest, limit, cancellationToken);
        }

        // The final result is already saved. Keep the store's job order even when finish times tie or clocks change.
        return
        [
            .. outcomes.Select(outcome => outcome.JobId == published && outcome.State == JobState.Completed
                ? outcome with { PublicationCompleted = true }
                : outcome)
        ];
    }

    /// <summary>Combines saved findings with those in outcomes and applies the newest evidence.</summary>
    private static IReadOnlyList<Finding> LoadLatestFindings(
        IReadOnlyList<Finding> saved,
        IReadOnlyList<ReviewOutcome> outcomes) =>
        [
            .. saved
                .Concat(outcomes.SelectMany(outcome => outcome.Findings))
                .DistinctBy(finding => finding.IssueId)
                .Select(finding => finding with { Status = FindingEvidence.ReadStatus(finding, outcomes) })
        ];

    private static HashSet<string> FindResolvedEarlierIssues(
        MergeRequestFacts facts,
        IReadOnlyList<ReviewOutcome> outcomes,
        IReadOnlyList<Finding> findings)
    {
        ReviewOutcome[] current = [.. outcomes.Where(outcome => outcome.Revision == facts.Snapshot.Revision)];
        if (facts.DiscussionsResolvedByPeople.Count == 0 || !current.Any(RecommendationPolicy.IsCompleteFullReview))
        {
            return [];
        }

        return findings
            .Where(finding => finding.Status is FindingStatus.Open or FindingStatus.Uncertain)
            .Where(finding => finding.DiscussionId is { } id && facts.DiscussionsResolvedByPeople.Contains(id))
            .Where(finding => !current.Any(outcome => FindingEvidence.Mentions(outcome, finding.IssueId)))
            .Select(finding => finding.IssueId)
            .ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>
    /// Shows a job until its final result was published. Callers may pass a job that they read before its last stage
    /// change, so the later of the two stages counts, and a job that ended in the meantime is not shown as active.
    /// </summary>
    private static ReviewJob? FindActive(
        IReadOnlyList<ReviewJob> recent,
        Func<ReviewJob, bool> isPublished,
        ReviewJob? progress)
    {
        ReviewJob? saved = recent.FirstOrDefault(job =>
            job.State is JobState.Queued or JobState.Running && !isPublished(job));
        if (progress is null)
        {
            return saved;
        }

        ReviewJob? current = recent.FirstOrDefault(job => job.Id == progress.Id);
        if (current is null)
        {
            return progress;
        }

        if (!current.IsActive || isPublished(current))
        {
            return saved;
        }

        return current.Stage >= progress.Stage && current.State >= progress.State ? current : progress;
    }

    private static bool IsPublished(ReviewJob job, IReadOnlyList<ReviewOutcome> outcomes, Guid published) =>
        job.Id == published
        || outcomes.Any(outcome => outcome.JobId == job.Id && outcome.PublicationCompleted);

    /// <summary>Returns the newest run only when it ended without a result.</summary>
    private static ReviewJob? FindUnsuccessful(IReadOnlyList<ReviewJob> recent)
    {
        ReviewJob? newest = recent.FirstOrDefault(job =>
            job.State is not (JobState.Admitting or JobState.Declined));
        return newest?.State is JobState.Failed or JobState.Cancelled or JobState.Superseded ? newest : null;
    }

    /// <summary>
    /// Prefers the published full review that supports the recommendation. Later partial or unpublished results
    /// appear separately. Otherwise the newest full review stays visible.
    /// </summary>
    private static ReviewOutcome? ChooseFullReview(IReadOnlyList<ReviewOutcome> outcomes, RevisionIdentity? current)
    {
        ReviewOutcome[] full = [.. outcomes.Where(outcome => outcome.EffectiveScope == ReviewScopeKind.Full)];
        return full.FirstOrDefault(outcome => outcome.Revision == current && RecommendationPolicy.IsCompleteFullReview(outcome))
            ?? full.FirstOrDefault();
    }

    /// <summary>
    /// GitLab's own setting also makes a pipeline required. A project configured without CI can then still not be
    /// Ready while its pipeline fails, because GitLab would refuse the merge.
    /// </summary>
    private static CiPolicy ChooseCiPolicy(ProjectContext project, GitLabProject? settings) =>
        project.Ci == CiPolicy.Required || settings?.OnlyAllowMergeIfPipelineSucceeds == true
            ? CiPolicy.Required
            : CiPolicy.NotRequired;

    private async Task DeliverAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        SummaryModel model,
        CancellationToken cancellationToken)
    {
        IGitLabClient client = clients.Create(project);
        NoteDraft draft = new()
        {
            Client = client,
            MergeRequest = mergeRequest,
            Key = Key,
            Kind = PublicationKind.Summary,
            Marker = PublicationMarker.Summary(mergeRequest),
            Body = renderer.Render(model),
            SendAsync = async (body, token) =>
                new DeliveredNote(null, (await client.CreateNoteAsync(mergeRequest.Iid, body, token)).Id),
            FindAsync = async (marker, token) =>
                await NoteDelivery.FindNoteAsync(client, mergeRequest, marker, token) is { } note
                    ? new DeliveredNote(null, note.Id)
                    : null
        };
        await delivery.CreateOrEditAsync(draft, cancellationToken);
    }
}
