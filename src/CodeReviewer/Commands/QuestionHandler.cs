using System.Collections.Concurrent;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;
using CodeReviewer.Review;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Answers a question in the discussion where it was asked. A dispatcher model answers from saved evidence when that is
/// enough. Otherwise one reviewer reads the source.
/// </summary>
internal sealed class QuestionHandler(
    IReviewStore reviews,
    IReviewPublisher publisher,
    DispatcherClient dispatchers,
    SourceAnswerer sourceAnswerer,
    LocalDetailFilter filter,
    ISecretRedactor redactor)
{
    /// <summary>
    /// Finished answers that GitLab did not accept yet. A retry of the command sends the same answer again instead of
    /// running the models a second time.
    /// </summary>
    private readonly ConcurrentDictionary<(MergeRequestKey MergeRequest, long NoteId), string> _unsent = new();

    public async Task AnswerAsync(CommandContext context, string question, CancellationToken cancellationToken)
    {
        IReadOnlyList<GitLabDiscussion> discussions =
            await context.Client.ListDiscussionsAsync(context.Key.Iid, cancellationToken);
        GitLabDiscussion discussion = context.FindDiscussion(discussions);
        (MergeRequestKey, long) id = (context.Key, context.Note.Id);
        if (!_unsent.TryGetValue(id, out string? markdown))
        {
            markdown = await ComposeAsync(context, question, discussion, cancellationToken);
            _unsent[id] = markdown;
        }

        CommandReply reply = new(context.Key, context.Note.Id, "answer", discussion.Id, markdown);
        await publisher.ReplyAsync(context.Project, reply, cancellationToken);
        _unsent.TryRemove(id, out _);
    }

    private async Task<string> ComposeAsync(
        CommandContext context,
        string question,
        GitLabDiscussion discussion,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<Finding> findings = await reviews.ListFindingsAsync(context.Key, cancellationToken);
        IReadOnlyList<ReviewOutcome> outcomes = await LoadOutcomesAsync(context.Key, findings, cancellationToken);
        QuestionEvidence evidence = QuestionEvidence.Create(context, question, discussion, outcomes, findings);
        ModelAnswer? answer = await dispatchers.AskAsync(
            context.Key,
            evidence.AddTo(new CommandPrompt(redactor)).Render("answer.md"),
            PromptLibrary.Read("Schemas.answer.json"),
            ModelAnswer.ReadFromEvidence,
            cancellationToken);
        if (answer is { NeedsSource: false })
        {
            RevisionIdentity? reviewed = outcomes.FirstOrDefault()?.Revision;
            return await FormatAsync(context, answer, reviewed, "my saved review of", cancellationToken);
        }

        SourceAnswer inspected = await sourceAnswerer.AnswerAsync(context, evidence, cancellationToken);
        return inspected.Answer is null
            ? $"{inspected.Problem} Please ask again later."
            : await FormatAsync(context, inspected.Answer, inspected.Revision, "the source at", cancellationToken);
    }

    /// <summary>A confirming recheck can be older than the reviews shown in the prompt.</summary>
    private async Task<IReadOnlyList<ReviewOutcome>> LoadOutcomesAsync(
        MergeRequestKey key,
        IReadOnlyList<Finding> findings,
        CancellationToken cancellationToken)
    {
        HashSet<string> missing = findings
            .Where(finding => finding.LastJobId != finding.FirstJobId)
            .Select(finding => finding.IssueId)
            .ToHashSet(StringComparer.Ordinal);
        int limit = QuestionEvidence.MaxReviews;
        while (true)
        {
            IReadOnlyList<ReviewOutcome> outcomes = await reviews.ListOutcomesAsync(key, limit, cancellationToken);
            missing.ExceptWith(outcomes.SelectMany(outcome => outcome.Findings).Select(item => item.IssueId));
            if (missing.Count == 0 || outcomes.Count < limit)
            {
                return outcomes;
            }

            limit = checked(limit * 2);
        }
    }

    private async Task<string> FormatAsync(
        CommandContext context,
        ModelAnswer answer,
        RevisionIdentity? revision,
        string basis,
        CancellationToken cancellationToken)
    {
        string text = await filter.CleanAsync(context.Key, answer.Answer ?? string.Empty, cancellationToken);
        List<string> blocks = [AnswerFormatter.Format(text)];
        List<AnswerReference> references = [];
        foreach (AnswerReference reference in (answer.References ?? []).OfType<AnswerReference>())
        {
            string path = await filter.CleanAsync(context.Key, reference.Path ?? string.Empty, cancellationToken);
            references.Add(reference with { Path = path });
        }

        if (AnswerFormatter.FormatReferences(references) is string sources)
        {
            blocks.Add(sources);
        }

        if (revision is not null)
        {
            blocks.Add(DescribeBasis(context.MergeRequest, revision, basis));
        }

        return string.Join("\n\n", blocks);
    }

    private static string DescribeBasis(GitLabMergeRequest mergeRequest, RevisionIdentity revision, string basis)
    {
        string text = $"This answer is based on {basis} commit {GitLabMarkdown.InlineCode(revision.ShortHead)}";
        return string.Equals(mergeRequest.Sha, revision.HeadSha, StringComparison.OrdinalIgnoreCase)
            ? $"{text}."
            : $"{text}, which is older than the current commit, so newer changes are not included.";
    }
}
