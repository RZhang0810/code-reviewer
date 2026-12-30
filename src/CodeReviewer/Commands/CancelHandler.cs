using CodeReviewer.Merging;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;
using CodeReviewer.Recovery;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Stops the active review of a merge request, or the automatic merge after it. Any authorized requester may do this.
/// </summary>
internal sealed class CancelHandler(
    IJobStore jobs,
    ActiveJobs activeJobs,
    IReviewPublisher publisher,
    MergeCoordinator merges,
    ISecretRedactor redactor,
    ILogger<CancelHandler> logger)
{
    public async Task<string> CancelAsync(CommandContext context, CancellationToken cancellationToken)
    {
        ReviewJob? active = await jobs.GetActiveAsync(context.Key, cancellationToken);

        // A replayed or recovered cancel must not stop a review that was requested after it. Note IDs only grow.
        ReviewJob? job = active is not null && active.NoteId < context.Note.Id
            ? await jobs.RequestCancelAsync(context.Key, "Cancelled by a comment.", cancellationToken)
            : null;
        if (job is null && await merges.CancelAsync(context.Project, context.Key, context.Note.Id, cancellationToken))
        {
            string review = ReplyText.Command(context.Project, "fresh");
            await ReplyAsync(
                context,
                $"I will not merge this commit automatically. My approval stays. {review} starts a new review, which can lead to a merge again.",
                cancellationToken);
            return "Cancelled the automatic merge.";
        }

        if (job is null)
        {
            await ReplyAsync(context, await DescribeIdleAsync(context, cancellationToken), cancellationToken);
            return "Nothing to cancel.";
        }

        activeJobs.Cancel(job.Id);
        if (job.State == JobState.Cancelled)
        {
            await ShowCancelledAsync(context, job, cancellationToken);
        }

        string request = ReplyText.Describe(job.Request);
        string reply = job.State == JobState.Cancelled
            ? $"I cancelled the {request} before it started."
            : $"I am stopping the {request}. {ReplyText.Command(context.Project, "status")} shows when it has ended.";
        await ReplyAsync(context, reply, cancellationToken);
        return $"Cancelled review {job.Id:N}.";
    }

    /// <summary>A repeated cancel finds the review that its first attempt already stopped, so that case is named.</summary>
    private async Task<string> DescribeIdleAsync(CommandContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReviewJob> newest = await jobs.ListAsync(context.Key, 1, cancellationToken);
        return newest is [{ State: JobState.Cancelled }]
            ? "No review is active. The last one was cancelled."
            : "There is no active review to cancel.";
    }

    /// <summary>No worker runs a job that was cancelled in the queue, so its reaction and summary are updated here.</summary>
    private async Task ShowCancelledAsync(CommandContext context, ReviewJob job, CancellationToken cancellationToken)
    {
        await publisher.SetReactionAsync(
            context.Project,
            context.Key,
            job.NoteId,
            StatusReaction.Skipped,
            cancellationToken);
        try
        {
            await publisher.RefreshSummaryAsync(context.Project, context.Key, cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            logger.LogWarning(
                "{MergeRequest}: the review was cancelled, but the summary could not be updated: {Problem}",
                context.Key,
                redactor.Summarize(exception.Message));
        }
    }

    private Task ReplyAsync(CommandContext context, string markdown, CancellationToken cancellationToken) =>
        publisher.ReplyAsync(
            context.Project,
            new CommandReply(context.Key, context.Note.Id, "cancel", null, markdown),
            cancellationToken);
}
