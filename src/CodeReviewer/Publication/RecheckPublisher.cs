using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;

namespace CodeReviewer.Publication;

/// <summary>
/// Reports recheck verdicts in the threads of earlier findings. It resolves a thread only when the fix was verified,
/// the project allows it and nobody except the bot took part in the thread.
/// </summary>
internal sealed class RecheckPublisher(
    IGitLabClientFactory clients,
    IPublicationStore publications,
    IReviewStore reviews,
    RevisionGuard guard,
    FindingRenderer renderer,
    NoteDelivery delivery,
    MergeRequestLocks locks,
    ILogger<RecheckPublisher> logger)
{
    public async Task PublishAsync(
        ProjectContext project,
        ReviewJob job,
        RevisionIdentity revision,
        IReadOnlyList<RecheckResult> results,
        CancellationToken cancellationToken)
    {
        await guard.EnsureCurrentAsync(project, job.MergeRequest, revision, cancellationToken);
        IReadOnlyList<Finding> saved = await reviews.ListFindingsAsync(job.MergeRequest, cancellationToken);
        Dictionary<string, Finding> findings = saved.ToDictionary(finding => finding.IssueId);
        IGitLabClient client = clients.Create(project);
        foreach (RecheckResult result in results)
        {
            if (!findings.TryGetValue(result.IssueId, out Finding? finding))
            {
                logger.LogWarning("Recheck of {MergeRequest} names an unknown issue", job.MergeRequest);
                continue;
            }

            using IDisposable writing = await locks.AcquireAsync(job.MergeRequest, cancellationToken);
            await PublishOneAsync(client, job, revision, finding, result, cancellationToken);
        }
    }

    private async Task PublishOneAsync(
        IGitLabClient client,
        ReviewJob job,
        RevisionIdentity revision,
        Finding finding,
        RecheckResult result,
        CancellationToken cancellationToken)
    {
        MergeRequestKey mergeRequest = job.MergeRequest;
        GitLabDiscussion? thread = await FindThreadAsync(client, mergeRequest, finding, cancellationToken);
        if (thread is null)
        {
            // An advisory finding may never have had a thread. The summary reports its verdict.
            return;
        }

        if (!thread.IsUnresolved && (result.Verdict is RecheckVerdict.Fixed or RecheckVerdict.IntentionallyDismissed
            || result.Verdict == finding.LastRecheckVerdict))
        {
            return;
        }

        bool resolves = result.Verdict == RecheckVerdict.Fixed && MayResolve(client, job, finding, thread);
        GitLabLinks links = new(client.Project, mergeRequest.Iid);
        NoteDraft draft = FindingPublisher.CreateReplyDraft(
            client,
            mergeRequest,
            thread.Id,
            FindingPublisher.ReplyKey(finding.IssueId, job.Id),
            PublicationMarker.FindingReply(mergeRequest, finding.IssueId, job.Id, resolves),
            renderer.RenderRecheck(result, revision, links, resolves));
        await delivery.CreateOnceAsync(draft, cancellationToken);
        if (resolves)
        {
            await ResolveAsync(client, job, finding, cancellationToken);
        }
    }

    /// <summary>Returns the finding's thread only while the bot's own first note is still there.</summary>
    private async Task<GitLabDiscussion?> FindThreadAsync(
        IGitLabClient client,
        MergeRequestKey mergeRequest,
        Finding finding,
        CancellationToken cancellationToken)
    {
        string key = FindingPublisher.ThreadKey(finding.IssueId);
        string? discussionId = (await publications.GetAsync(mergeRequest, key, cancellationToken))?.DiscussionId
            ?? finding.DiscussionId;
        GitLabDiscussion? thread = discussionId is null
            ? null
            : await client.GetDiscussionAsync(mergeRequest.Iid, discussionId, cancellationToken);
        string marker = PublicationMarker.Finding(mergeRequest, finding.IssueId).Text;
        return thread is not null && FindingPublisher.IsOwnThread(client, mergeRequest, thread, marker) ? thread : null;
    }

    /// <summary>
    /// A comment by anyone else makes the thread human-owned. So does reopening it: the bot never reopens a thread, so
    /// an open thread in which an earlier job announced the resolution was reopened by a person.
    /// </summary>
    private static bool MayResolve(IGitLabClient client, ReviewJob job, Finding finding, GitLabDiscussion thread)
    {
        ProjectContext project = client.Project;
        return project.Settings.ResolveVerifiedFixes
            && thread.IsUnresolved
            && thread.Notes.All(note => note.System || note.Author?.Id == project.Bot.UserId)
            && !thread.Notes.Any(note =>
                PublicationMarker.IsEarlierResolution(note.Body, job.MergeRequest, finding.IssueId, job.Id));
    }

    /// <summary>Reads the thread again, because someone may have answered in the meantime. A failure leaves it open.</summary>
    private async Task ResolveAsync(
        IGitLabClient client,
        ReviewJob job,
        Finding finding,
        CancellationToken cancellationToken)
    {
        try
        {
            GitLabDiscussion? thread = await FindThreadAsync(client, job.MergeRequest, finding, cancellationToken);
            if (thread is not null && MayResolve(client, job, finding, thread))
            {
                await client.ResolveDiscussionAsync(job.MergeRequest.Iid, thread.Id, cancellationToken);
            }
        }
        catch (GitLabException exception)
        {
            logger.LogWarning(
                "The thread of {IssueId} on {MergeRequest} was not resolved ({Failure}): {Reason}",
                finding.IssueId,
                job.MergeRequest,
                exception.Failure,
                exception.Message);
        }
    }
}
