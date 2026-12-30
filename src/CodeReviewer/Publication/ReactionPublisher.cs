using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Publication;

/// <summary>
/// Shows the state of the work as the bot's single status reaction on the requesting comment. Reactions are optional,
/// so a failure never affects the review.
/// </summary>
internal sealed class ReactionPublisher(
    IGitLabClientFactory clients,
    MergeRequestLocks locks,
    ILogger<ReactionPublisher> logger)
{
    private static readonly IReadOnlyDictionary<StatusReaction, string> Names = new Dictionary<StatusReaction, string>
    {
        [StatusReaction.Received] = "eyes",
        [StatusReaction.Done] = "white_check_mark",
        [StatusReaction.Skipped] = "fast_forward",
        [StatusReaction.Failed] = "x"
    };

    public async Task SetAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        long noteId,
        StatusReaction reaction,
        CancellationToken cancellationToken)
    {
        try
        {
            using IDisposable writing = await locks.AcquireAsync(mergeRequest, cancellationToken);
            await ReplaceAsync(project, mergeRequest, noteId, Names[reaction], cancellationToken);
        }
        catch (Exception exception) when (
            exception is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "Could not set the status reaction on note {NoteId} of {MergeRequest}: {Reason}",
                noteId,
                mergeRequest,
                exception is GitLabException ? exception.Message : exception.GetType().Name);
        }
    }

    /// <summary>Adds the new reaction first, so the comment never loses its status when the second step fails.</summary>
    private async Task ReplaceAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        long noteId,
        string name,
        CancellationToken cancellationToken)
    {
        IGitLabClient client = clients.Create(project);
        IReadOnlyList<GitLabReaction> reactions =
            await client.ListNoteReactionsAsync(mergeRequest.Iid, noteId, cancellationToken);
        GitLabReaction[] own = [.. reactions.Where(reaction => reaction.User?.Id == project.Bot.UserId)];
        if (own.All(reaction => reaction.Name != name))
        {
            await client.AddNoteReactionAsync(mergeRequest.Iid, noteId, name, cancellationToken);
        }

        foreach (GitLabReaction reaction in own.Where(item => item.Name != name && Names.Values.Contains(item.Name)))
        {
            await client.RemoveNoteReactionAsync(mergeRequest.Iid, noteId, reaction.Id, cancellationToken);
        }
    }
}
