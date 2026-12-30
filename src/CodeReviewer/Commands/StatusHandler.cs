using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Commands;

/// <summary>Reports the active review or the last result. It never schedules anything.</summary>
internal sealed class StatusHandler(
    IJobStore jobs,
    IReviewStore reviews,
    IPublicationStore publications,
    IReviewPublisher publisher,
    TimeProvider time)
{
    private const int HistoryLimit = 50;

    public async Task ReplyAsync(CommandContext context, CancellationToken cancellationToken)
    {
        ReviewJob? active = await jobs.GetActiveAsync(context.Key, cancellationToken);
        List<string> sentences = active is not null
            ? DescribeActive(active)
            : await DescribeLastAsync(context, cancellationToken);
        string? summary = await MergeRequestLinks.FindSummaryAsync(
            publications,
            context.Key,
            context.MergeRequest,
            cancellationToken);
        if (summary is not null)
        {
            sentences.Add($"Details are in the {summary}.");
        }

        CommandReply reply = new(context.Key, context.Note.Id, "status", null, string.Join(' ', sentences));
        await publisher.ReplyAsync(context.Project, reply, cancellationToken);
    }

    private List<string> DescribeActive(ReviewJob job)
    {
        List<string> sentences = [$"There is an active {ReplyText.Describe(job.Request)}. It {DescribeStage(job)}."];
        if (job.Revision is not null)
        {
            sentences.Add($"It covers commit {GitLabMarkdown.InlineCode(job.Revision.ShortHead)}.");
        }

        if (job.CancelRequested)
        {
            sentences.Add("It was asked to stop.");
        }

        return sentences;
    }

    private string DescribeStage(ReviewJob job)
    {
        if (job.State != JobState.Running)
        {
            return $"was requested {FormatAge(job.CreatedAt)} ago and waits to start";
        }

        string work = job.Stage switch
        {
            JobStage.Reviewing => "is reviewing the code",
            JobStage.Verifying => "is verifying the findings",
            JobStage.Publishing => "is publishing the results",
            JobStage.Finished => "is finishing",
            _ => "is preparing the source"
        };
        return $"{work} and started {FormatAge(job.StartedAt ?? job.CreatedAt)} ago";
    }

    private async Task<List<string>> DescribeLastAsync(CommandContext context, CancellationToken cancellationToken)
    {
        IReadOnlyList<ReviewJob> history = await jobs.ListAsync(context.Key, HistoryLimit, cancellationToken);
        ReviewJob? last = history.FirstOrDefault(job => job.State != JobState.Declined);
        if (last is null)
        {
            string review = ReplyText.Command(context.Project, "review");
            return [$"I have not reviewed this merge request yet. {review} starts a review."];
        }

        List<string> sentences =
        [
            "No review is active.",
            $"The last {ReplyText.Describe(last.Request)} {DescribeEnd(last)}."
        ];
        ReviewOutcome? outcome = await reviews.GetOutcomeAsync(last.Id, cancellationToken);
        if (outcome is not null)
        {
            sentences.Add(DescribeRevision(context, outcome.Revision));
        }

        return sentences;
    }

    /// <summary>The stored reason stays local, because it can contain details of this computer.</summary>
    private string DescribeEnd(ReviewJob job)
    {
        string result = job.State switch
        {
            JobState.Completed => "completed",
            JobState.Partial => "finished with incomplete coverage",
            JobState.Cancelled => "was cancelled",
            JobState.Superseded => "stopped because the merge request changed or closed",
            _ => "failed. The reason is in the reviewer's local log. It ended"
        };
        return job.FinishedAt is DateTimeOffset finished ? $"{result} {FormatAge(finished)} ago" : result;
    }

    private static string DescribeRevision(CommandContext context, RevisionIdentity revision)
    {
        string commit = GitLabMarkdown.InlineCode(revision.ShortHead);
        return string.Equals(context.MergeRequest.Sha, revision.HeadSha, StringComparison.OrdinalIgnoreCase)
            ? $"It covers the current commit {commit}."
            : $"It covers commit {commit}, which is no longer the current one.";
    }

    private string FormatAge(DateTimeOffset since)
    {
        TimeSpan age = time.GetUtcNow() - since;
        return age switch
        {
            { TotalMinutes: < 2 } => "a moment",
            { TotalHours: < 2 } => $"{(int)age.TotalMinutes} minutes",
            { TotalDays: < 2 } => $"{(int)age.TotalHours} hours",
            _ => $"{(int)age.TotalDays} days"
        };
    }
}
