using CodeReviewer.Checkout;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Review;

internal sealed class ReviewPreparer(
    IGitLabClientFactory clients,
    IRevisionReader revisions,
    ICheckoutManager checkouts,
    ISourceInspector inspector,
    IJobStore jobs,
    IReviewStore reviews,
    RecheckStore rechecks,
    IPublicationStore publications,
    ITrackingStore tracking,
    ScopeResolver scopes,
    EvidenceBuilder evidence,
    ReviewFacts facts,
    HostIdentity host,
    ISecretRedactor redactor,
    TimeProvider time,
    ILogger<ReviewPreparer> logger) : IReviewPreparer
{
    private const string ActiveState = "active";

    public async Task<PreparedReview> PrepareAsync(
        ProjectContext project,
        ReviewJob job,
        CancellationToken cancellationToken)
    {
        try
        {
            return await PrepareCurrentRevisionAsync(project, job, cancellationToken);
        }
        catch (Exception exception) when (!PreparationFailures.IsFinal(exception))
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(
                "Preparation of job {JobId} for {MergeRequest} failed with {ErrorType}: {Detail}",
                job.Id,
                job.MergeRequest,
                exception.GetType().Name,
                redactor.Summarize(exception.Message));
            throw PreparationFailures.Translate(exception);
        }
    }

    private async Task<PreparedReview> PrepareCurrentRevisionAsync(
        ProjectContext project,
        ReviewJob job,
        CancellationToken cancellationToken)
    {
        IGitLabClient client = clients.Create(project);
        (GitLabMergeRequest mergeRequest, RevisionIdentity? current) =
            await revisions.ReadAsync(project, job.MergeRequest.Iid, cancellationToken);
        ConfirmOpen(mergeRequest);
        await ConfirmRequesterAsync(project, client, job, cancellationToken);
        RevisionIdentity revision = current ?? throw new ReviewFailedException(
            "GitLab has not finished computing the diff of this merge request.",
            retryable: true);
        if (job.Revision is not null)
        {
            ConfirmSame(job.Revision, revision);
        }

        ICheckoutLease lease = await AcquireCheckoutAsync(project, job, revision, cancellationToken);
        try
        {
            return await PrepareCheckoutAsync(project, client, job, mergeRequest, lease, revision, cancellationToken);
        }
        catch
        {
            await lease.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// The checkout is recorded before it is created, so one left by an interrupted attempt is still removed when the
    /// merge request closes. A conflict is recorded as well, because the operator has to resolve it.
    /// </summary>
    private async Task<ICheckoutLease> AcquireCheckoutAsync(
        ProjectContext project,
        ReviewJob job,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        await tracking.SetCheckoutAsync(job.MergeRequest, present: true, problem: null, cancellationToken);
        try
        {
            return await checkouts.AcquireAsync(project, job.MergeRequest, revision, cancellationToken);
        }
        catch (CheckoutConflictException exception)
        {
            string problem = redactor.Summarize(exception.Message);
            await tracking.SetCheckoutAsync(job.MergeRequest, present: true, problem, cancellationToken);
            throw;
        }
    }

    private async Task<PreparedReview> PrepareCheckoutAsync(
        ProjectContext project,
        IGitLabClient client,
        ReviewJob job,
        GitLabMergeRequest mergeRequest,
        ICheckoutLease lease,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        ChangeSet full = await inspector.CompareAsync(lease, revision.BaseSha, revision.HeadSha, cancellationToken);
        if (full.Files.Count == 0 && job.Request.Scope.Kind != ReviewScopeKind.Recheck)
        {
            throw new ReviewFailedException("The merge request has no changes to review.", retryable: false);
        }

        facts.Describe(job.Id, mergeRequest, full);
        EvidenceDiffCheck diffCheck = await CompareWithGitLabAsync(client, job, full, cancellationToken);
        if (diffCheck.Gaps.Count > 0)
        {
            await ConfirmStillCurrentAsync(project, job, revision, cancellationToken);
        }

        IReadOnlyList<Finding> findings = await reviews.ListFindingsAsync(job.MergeRequest, cancellationToken);
        IReadOnlyList<GitLabDiscussion> discussions = await client.ListDiscussionsAsync(job.MergeRequest.Iid, cancellationToken);
        IReadOnlyList<PublicationIntent> intents = await publications.ListAsync(job.MergeRequest, cancellationToken);
        DiscussionOwnership ownership = new(project.Bot, intents, findings);
        HashSet<string> resolved = discussions
            .Where(thread => thread.IsResolvable && !thread.IsUnresolved)
            .Select(ownership.FindingOf)
            .OfType<Finding>()
            .Select(finding => finding.IssueId)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<Finding> selected = findings
            .Where(finding => finding.FirstJobId != job.Id)
            .Where(finding => job.Request.Scope.Kind == ReviewScopeKind.Recheck
                || finding.Status is FindingStatus.Fixed or FindingStatus.Dismissed
                || (finding.LastRecheckVerdict is not null && finding.DiscussionId is null)
                || resolved.Contains(finding.IssueId))
            .ToList();
        IReadOnlyList<Finding> targets = await rechecks.CaptureAsync(job.Id, selected, cancellationToken);
        ScopeDecision scope = await scopes.ResolveAsync(project, job, revision, lease, full, targets, cancellationToken);
        scope = scope with { Rechecked = targets };
        ReviewJob prepared = await SaveAsync(job, revision, scope, cancellationToken);

        EvidenceSources sources = new()
        {
            Project = project,
            Job = prepared,
            MergeRequest = mergeRequest,
            Revision = revision,
            Lease = lease,
            Full = full,
            Scope = scope,
            DiffCheck = diffCheck,
            Findings = findings,
            Commits = await client.ListCommitsAsync(job.MergeRequest.Iid, cancellationToken),
            Discussions = discussions,
            Publications = intents
        };
        ReviewEvidence built = await evidence.BuildAsync(sources, cancellationToken);
        logger.LogInformation(
            "Prepared job {JobId} for {MergeRequest} at {Head}: {Scope} scope, {Eligible} of {Changed} changed files, {Gaps} gaps",
            job.Id,
            job.MergeRequest,
            revision.ShortHead,
            scope.Kind,
            built.EligiblePaths.Count,
            full.Files.Count,
            built.Gaps.Count);
        return new PreparedReview(project, prepared, lease, built);
    }

    /// <summary>
    /// GitLab's own list is only a cross-check, because Git compares the same pinned commits. A response that GitLab
    /// cannot produce, for example for a very large diff, must not make such a merge request unreviewable.
    /// </summary>
    private async Task<EvidenceDiffCheck> CompareWithGitLabAsync(
        IGitLabClient client,
        ReviewJob job,
        ChangeSet full,
        CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<GitLabDiffFile> files = await client.ListDiffsAsync(job.MergeRequest.Iid, cancellationToken);
            return EvidenceDiffCheck.Compare(files, full);
        }
        catch (GitLabException exception) when (exception.Failure is not (
            GitLabFailure.Unauthorized or GitLabFailure.Forbidden or GitLabFailure.RateLimited))
        {
            logger.LogWarning(
                "GitLab's diff list for {MergeRequest} could not be read: {Detail}",
                job.MergeRequest,
                redactor.Summarize(exception.Message));
            return EvidenceDiffCheck.Unavailable;
        }
    }

    private async Task<ReviewJob> SaveAsync(
        ReviewJob job,
        RevisionIdentity revision,
        ScopeDecision scope,
        CancellationToken cancellationToken)
    {
        bool saved = await jobs.SetPreparedAsync(
            job.Id,
            host.LeaseOwner,
            revision,
            scope.Kind,
            scope.Note,
            scope.IncrementalFromSha,
            PromptLibrary.Version,
            cancellationToken);
        if (!saved)
        {
            throw new LeaseLostException(job.Id);
        }

        return job with
        {
            Revision = revision,
            EffectiveScope = scope.Kind,
            ScopeNote = scope.Note,
            IncrementalFromSha = scope.IncrementalFromSha,
            PromptVersion = PromptLibrary.Version
        };
    }

    /// <summary>A push between two reads also makes the file lists differ, and then this revision is simply outdated.</summary>
    private async Task ConfirmStillCurrentAsync(
        ProjectContext project,
        ReviewJob job,
        RevisionIdentity revision,
        CancellationToken cancellationToken)
    {
        (GitLabMergeRequest mergeRequest, RevisionIdentity? current) =
            await revisions.ReadAsync(project, job.MergeRequest.Iid, cancellationToken);
        ConfirmOpen(mergeRequest);
        if (current is not null)
        {
            ConfirmSame(revision, current);
        }
    }

    private static void ConfirmOpen(GitLabMergeRequest mergeRequest)
    {
        if (mergeRequest.IsOpen)
        {
            return;
        }

        string reason = mergeRequest.State switch
        {
            "merged" => "The merge request was merged.",
            "closed" => "The merge request was closed.",
            _ => "The merge request is no longer open."
        };
        throw new ReviewSupersededException(reason, mergeRequestOpen: false);
    }

    private static void ConfirmSame(RevisionIdentity expected, RevisionIdentity current)
    {
        if (current != expected)
        {
            throw new ReviewSupersededException(
                "The merge request changed after this review started.",
                mergeRequestOpen: true);
        }
    }

    private async Task ConfirmRequesterAsync(
        ProjectContext project,
        IGitLabClient client,
        ReviewJob job,
        CancellationToken cancellationToken)
    {
        GitLabMember? member = project.AllowedRequesterIds.Contains(job.RequesterId)
            ? await client.GetMemberAsync(job.RequesterId, cancellationToken)
            : null;
        if (member is null || !IsAllowed(project, job, member))
        {
            throw new ReviewFailedException(
                "The requester is no longer allowed to request reviews for this project.",
                retryable: false);
        }
    }

    private bool IsAllowed(ProjectContext project, ReviewJob job, GitLabMember member)
    {
        DateOnly today = DateOnly.FromDateTime(time.GetUtcNow().UtcDateTime);
        return member.Id == job.RequesterId
            && string.Equals(member.State, ActiveState, StringComparison.Ordinal)
            && member.AccessLevel >= project.MinimumAccessLevel
            && (member.ExpiresAt is null || member.ExpiresAt > today);
    }
}
