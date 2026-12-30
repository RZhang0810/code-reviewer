using CodeReviewer.GitLab;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Publication;

internal sealed class ReviewPublisher(
    IGitLabClientFactory clients,
    IJobStore jobs,
    ISecretRedactor redactor,
    SummaryPublisher summary,
    FindingPublisher findingPublisher,
    RecheckPublisher recheckPublisher,
    ReactionPublisher reactions,
    NoteDelivery delivery,
    MergeRequestLocks locks) : IReviewPublisher
{
    public async Task ReplyAsync(ProjectContext project, CommandReply reply, CancellationToken cancellationToken)
    {
        using IDisposable writing = await locks.AcquireAsync(reply.MergeRequest, cancellationToken);
        IGitLabClient client = clients.Create(project);
        NoteDraft draft = new()
        {
            Client = client,
            MergeRequest = reply.MergeRequest,
            Key = $"reply:{reply.NoteId}:{reply.Purpose}",
            Kind = PublicationKind.CommandReply,
            Marker = PublicationMarker.CommandReply(reply.MergeRequest, reply.NoteId, reply.Purpose),
            Body = redactor.Redact(reply.Markdown),
            SendAsync = (body, token) => SendReplyAsync(client, reply, body, token),
            FindAsync = async (marker, token) =>
                await NoteDelivery.FindNoteAsync(client, reply.MergeRequest, marker, token) is { } note
                    ? new DeliveredNote(reply.DiscussionId, note.Id)
                    : null
        };
        await delivery.CreateOnceAsync(draft, cancellationToken);
    }

    public Task SetReactionAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        long noteId,
        StatusReaction reaction,
        CancellationToken cancellationToken) =>
        reactions.SetAsync(project, mergeRequest, noteId, reaction, cancellationToken);

    public Task PublishProgressAsync(ProjectContext project, ReviewJob job, CancellationToken cancellationToken) =>
        summary.PublishProgressAsync(project, job, cancellationToken);

    public async Task<IReadOnlyList<Finding>> PublishFindingsAsync(
        ProjectContext project,
        ReviewJob job,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        RevisionIdentity revision = await GetRevisionAsync(job, cancellationToken);
        return await findingPublisher.PublishAsync(project, job, revision, findings, cancellationToken);
    }

    public async Task PublishRechecksAsync(
        ProjectContext project,
        ReviewJob job,
        IReadOnlyList<RecheckResult> results,
        CancellationToken cancellationToken)
    {
        RevisionIdentity revision = await GetRevisionAsync(job, cancellationToken);
        await recheckPublisher.PublishAsync(project, job, revision, results, cancellationToken);
    }

    public Task RefreshSummaryAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        CancellationToken cancellationToken) =>
        summary.RefreshAsync(project, mergeRequest, cancellationToken);

    /// <summary>A partial result also gets the reaction for finished work. The summary explains what is missing.</summary>
    public async Task PublishOutcomeAsync(
        ProjectContext project,
        ReviewJob job,
        ReviewOutcome outcome,
        CancellationToken cancellationToken)
    {
        await summary.PublishOutcomeAsync(project, outcome, cancellationToken);
        try
        {
            await reactions.SetAsync(project, job.MergeRequest, job.NoteId, StatusReaction.Done, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // The result is already visible, so a missing reaction must not turn it into a cancelled publication.
        }
    }

    /// <summary>Answers in the thread of the command, or on the merge request when that thread was deleted.</summary>
    private static async Task<DeliveredNote> SendReplyAsync(
        IGitLabClient client,
        CommandReply reply,
        string body,
        CancellationToken cancellationToken)
    {
        if (reply.DiscussionId is not null)
        {
            try
            {
                long noteId = (await client.ReplyAsync(reply.MergeRequest.Iid, reply.DiscussionId, body, cancellationToken)).Id;
                return new DeliveredNote(reply.DiscussionId, noteId);
            }
            catch (GitLabException exception) when (exception.Failure == GitLabFailure.NotFound)
            {
                // Fall through to a plain comment. If the merge request itself is gone, that call reports it.
            }
        }

        return new DeliveredNote(null, (await client.CreateNoteAsync(reply.MergeRequest.Iid, body, cancellationToken)).Id);
    }

    /// <summary>The caller may hold a copy of the job from before its revision was saved.</summary>
    private async Task<RevisionIdentity> GetRevisionAsync(ReviewJob job, CancellationToken cancellationToken) =>
        job.Revision
        ?? (await jobs.GetAsync(job.Id, cancellationToken))?.Revision
        ?? throw new InvalidOperationException($"Job {job.Id:N} has no saved revision to publish for.");
}
