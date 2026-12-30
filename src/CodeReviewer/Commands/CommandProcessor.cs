using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Commands;

/// <summary>
/// Handles one stored command. The order matters: confirm the comment, find the mention, confirm the merge request,
/// authorize, and only then interpret and act. Nothing is written and no model runs before the author is authorized,
/// except for the refusal itself.
/// </summary>
internal sealed class CommandProcessor(
    IGitLabClientFactory clients,
    ITrackingStore tracking,
    IInboxStore inbox,
    HostIdentity host,
    InboxSignal signal,
    IJobStore jobs,
    IPublicationStore publications,
    IReviewPublisher publisher,
    RequesterAuthorizer authorizer,
    NoteEditGuard edits,
    LocalDetailFilter filter,
    CommandInterpreter interpreter,
    ReviewAdmission admission,
    QuestionHandler questions,
    StatusHandler status,
    CancelHandler cancel) : ICommandProcessor
{
    /// <summary>The result for ordinary conversation, which is most of what arrives.</summary>
    public const string NotAddressed = "Ignored: the comment does not address the bot.";

    private const int HistoryLimit = 100;
    private const string MergeRequestNote = "MergeRequest";

    private readonly SemaphoreSlim _questionSlots = new(InboxWorker.MaxParallelQuestions);

    public async Task<string?> ProcessAsync(
        ProjectContext project,
        InboxEntry entry,
        CancellationToken cancellationToken)
    {
        if (entry.MergeRequest is not MergeRequestKey key || entry.Data.NoteId is not long noteId)
        {
            return "Ignored: the entry names no merge request comment.";
        }

        string? result = await FinishEarlierAttemptAsync(project, key, noteId, cancellationToken)
            ?? await HandleNoteAsync(project, entry, key, noteId, cancellationToken);

        if (result is not null)
        {
            edits.Forget(key, noteId);
        }

        return result;
    }

    /// <summary>
    /// Recognizes work already carried out before its entry could be completed, for example because the host stopped.
    /// Returns null when the command still has to be handled.
    /// </summary>
    private async Task<string?> FinishEarlierAttemptAsync(
        ProjectContext project,
        MergeRequestKey key,
        long noteId,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<ReviewJob> history = await jobs.ListAsync(key, HistoryLimit, cancellationToken);
        ReviewJob? job = history.FirstOrDefault(item => item.NoteId == noteId);
        if (job is not null && job.State is not (JobState.Admitting or JobState.Declined))
        {
            return await admission.ResumeAsync(project, job, cancellationToken);
        }

        string replyKeys = $"reply:{noteId}:";
        IReadOnlyList<PublicationIntent> intents = await publications.ListAsync(key, cancellationToken);
        bool answered = intents.Any(intent =>
            intent.Kind == PublicationKind.CommandReply
            && intent.Delivered
            && intent.Key.StartsWith(replyKeys, StringComparison.Ordinal));
        return answered && job?.State != JobState.Admitting ? "Already answered." : null;
    }

    private async Task<string?> HandleNoteAsync(
        ProjectContext project,
        InboxEntry entry,
        MergeRequestKey key,
        long noteId,
        CancellationToken cancellationToken)
    {
        IGitLabClient client = clients.Create(project);
        GitLabNote? note = await client.GetNoteAsync(key.Iid, noteId, cancellationToken);
        if (note?.Author is not GitLabUser author)
        {
            return "Ignored: the comment no longer exists or has no author.";
        }

        string? problem = FindNoteProblem(project, entry, key, note, author)
            ?? await FindAgeProblemAsync(project.Key, note, cancellationToken);
        if (problem is not null)
        {
            return $"Ignored: {problem}";
        }

        if (MentionParser.Parse(note.Body, MentionParser.GetNames(project)) is not AddressedComment comment)
        {
            return NotAddressed;
        }

        if (!await edits.HasOriginalTextAsync(client, key, note, cancellationToken))
        {
            return "Ignored: the original comment text could not be confirmed. A new comment is needed.";
        }

        if (await TryReadMergeRequestAsync(client, key, cancellationToken) is not GitLabMergeRequest mergeRequest)
        {
            return "Ignored: the merge request no longer exists or does not match the comment.";
        }

        CommandContext context = new(project, client, key, mergeRequest, note, author);
        if (!await authorizer.IsAllowedAsync(project, client, author, cancellationToken))
        {
            await ReplyAsync(context, "refusal", ReplyText.Refusal, cancellationToken);
            return "Refused: the author is not an allowed requester with the required role.";
        }

        // A released question must never turn into a review on replay after a later cancel has already run.
        ReviewCommand command = entry.HoldsOrder
            ? await interpreter.InterpretAsync(key, comment, cancellationToken)
            : CommandParser.Simple(comment, CommandIntent.Question);
        return await ExecuteAsync(context, entry, command, cancellationToken);
    }

    /// <summary>Questions, status, help and cancel never depend on the state of a review or of the merge request.</summary>
    private async Task<string?> ExecuteAsync(
        CommandContext context,
        InboxEntry entry,
        ReviewCommand command,
        CancellationToken cancellationToken)
    {
        switch (command.Intent)
        {
            case CommandIntent.Question:
                return await AnswerQuestionAsync(context, entry, command.Text, cancellationToken);
            case CommandIntent.Status:
                await status.ReplyAsync(context, cancellationToken);
                return "Reported the status.";
            case CommandIntent.Help:
                await ReplyAsync(context, "help", ReplyText.Help(context.Project), cancellationToken);
                return "Listed the commands.";
            case CommandIntent.Cancel:
                return await cancel.CancelAsync(context, cancellationToken);
            case CommandIntent.Review when command.Review is not null:
                return await admission.AdmitAsync(context, command.Review, cancellationToken);
            default:
                await ClarifyAsync(context, command, cancellationToken);
                return "Replied without acting on the request.";
        }
    }

    private async Task<string?> AnswerQuestionAsync(
        CommandContext context,
        InboxEntry entry,
        string question,
        CancellationToken cancellationToken)
    {
        if (entry.HoldsOrder)
        {
            if (!await inbox.ReleaseOrderAsync(entry.Id, host.LeaseOwner, cancellationToken))
            {
                return null;
            }

            signal.Notify();
        }

        // New commands can all turn out to be questions. Never wait here in the last inbox slot.
        if (!_questionSlots.Wait(0, cancellationToken))
        {
            return null;
        }

        try
        {
            await questions.AnswerAsync(context, question, cancellationToken);
            return "Answered a question.";
        }
        finally
        {
            _questionSlots.Release();
        }
    }

    /// <summary>The question can come from a model, so local details are removed before it is published.</summary>
    private async Task ClarifyAsync(CommandContext context, ReviewCommand command, CancellationToken cancellationToken)
    {
        string text = command.Clarification ?? string.Empty;
        string question = await filter.CleanAsync(context.Key, text, cancellationToken);
        string reply = ReplyText.Clarification(context.Project, question);
        await ReplyAsync(context, "clarification", reply, cancellationToken);
    }

    /// <summary>Compares the comment that GitLab returns now with the event that was accepted.</summary>
    private static string? FindNoteProblem(
        ProjectContext project,
        InboxEntry entry,
        MergeRequestKey key,
        GitLabNote note,
        GitLabUser author)
    {
        bool belongsHere = note.Id == entry.Data.NoteId
            && (note.NoteableType is null || note.NoteableType == MergeRequestNote)
            && (note.NoteableIid is null || note.NoteableIid == key.Iid)
            && (note.ProjectId is null || note.ProjectId == key.ProjectId);
        if (!belongsHere)
        {
            return "the comment does not belong to this merge request.";
        }

        if (note.System || note.Internal)
        {
            return "the comment is a system or internal note.";
        }

        if (author.Id == project.Bot.UserId)
        {
            return "the bot wrote the comment.";
        }

        return author.Id != entry.Data.AuthorId ? "the comment's author does not match the event." : null;
    }

    private async Task<string?> FindAgeProblemAsync(
        ProjectKey project,
        GitLabNote note,
        CancellationToken cancellationToken)
    {
        DateTimeOffset cutover = await tracking.GetProjectCutoverAsync(project, cancellationToken);
        return note.CreatedAt < cutover ? "the comment is older than the cutover." : null;
    }

    private static async Task<GitLabMergeRequest?> TryReadMergeRequestAsync(
        IGitLabClient client,
        MergeRequestKey key,
        CancellationToken cancellationToken)
    {
        try
        {
            GitLabMergeRequest mergeRequest = await client.GetMergeRequestAsync(key.Iid, cancellationToken);
            bool matches = mergeRequest.Iid == key.Iid
                && mergeRequest.ProjectId == key.ProjectId
                && (mergeRequest.TargetProjectId is null || mergeRequest.TargetProjectId == key.ProjectId);
            return matches ? mergeRequest : null;
        }
        catch (GitLabException exception) when (exception.Failure == GitLabFailure.NotFound)
        {
            return null;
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
