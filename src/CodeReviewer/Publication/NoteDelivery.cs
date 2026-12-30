using System.Security.Cryptography;
using System.Text;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;

namespace CodeReviewer.Publication;

/// <summary>
/// Delivers notes without duplicates. The intent is saved before each write. After an unclear response or a crash the
/// note is searched by marker and bot author before anything is sent again.
/// </summary>
internal sealed class NoteDelivery(IPublicationStore store, TimeProvider clock, ILogger<NoteDelivery> logger)
{
    private const int MaximumTries = 3;

    /// <summary>GitLab accepts 1,000,000 characters. Staying far below keeps notes readable and quick to render.</summary>
    private const int MaximumBodyLength = 250_000;

    private static readonly TimeSpan DefaultRateLimitWait = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan MaximumRateLimitWait = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan EditRetryWait = TimeSpan.FromSeconds(2);

    /// <summary>GitLab can finish a request after the connection broke, so the search waits a little longer each time.</summary>
    private static readonly TimeSpan[] SearchWaits =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(6)];

    /// <summary>Sends the note unless it was already delivered, and returns its IDs.</summary>
    public async Task<DeliveredNote> CreateOnceAsync(NoteDraft draft, CancellationToken cancellationToken)
    {
        PublicationIntent intent = await BeginAsync(draft, cancellationToken);
        if (intent.Delivered && intent.NoteId is long noteId)
        {
            return new DeliveredNote(intent.DiscussionId, noteId);
        }

        string body = Compose(draft.Body, intent.Marker);
        if (intent.Attempts > 0)
        {
            DeliveredNote? earlier = await draft.FindAsync(intent.Marker, cancellationToken);
            if (earlier is not null)
            {
                logger.LogInformation("Recovered the note for {Key} on {MergeRequest}", draft.Key, draft.MergeRequest);
                await ConfirmAsync(draft, body, earlier);
                return earlier;
            }
        }

        return await SendAsync(draft, body, intent.Marker, cancellationToken);
    }

    /// <summary>Edits the bot's note when its text changed. Creates it when it does not exist or was deleted.</summary>
    public async Task CreateOrEditAsync(NoteDraft draft, CancellationToken cancellationToken)
    {
        PublicationIntent intent = await BeginAsync(draft, cancellationToken);
        string body = Compose(draft.Body, intent.Marker);
        if (intent.Delivered && string.Equals(intent.BodyHash, Hash(body), StringComparison.Ordinal))
        {
            return;
        }

        DeliveredNote? target = intent.NoteId is long noteId
            ? new DeliveredNote(intent.DiscussionId, noteId)
            : await draft.FindAsync(intent.Marker, cancellationToken);
        if (target is not null)
        {
            if (await TryEditAsync(draft, target, body, intent.Marker, cancellationToken))
            {
                return;
            }

            await store.ResetAsync(draft.MergeRequest, draft.Key, cancellationToken);
        }

        await SendAsync(draft, body, intent.Marker, cancellationToken);
    }

    private Task<PublicationIntent> BeginAsync(NoteDraft draft, CancellationToken cancellationToken) =>
        store.BeginAsync(draft.MergeRequest, draft.Key, draft.Kind, draft.Marker.Text, cancellationToken);

    private async Task<DeliveredNote> SendAsync(
        NoteDraft draft,
        string body,
        string marker,
        CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            await store.RecordAttemptAsync(draft.MergeRequest, draft.Key, cancellationToken);
            try
            {
                DeliveredNote sent = await draft.SendAsync(body, cancellationToken);
                await ConfirmAsync(draft, body, sent);
                return sent;
            }
            catch (GitLabException exception) when (exception.IsTransient)
            {
                LogRetry(draft, exception, attempt);
                if (exception.Failure == GitLabFailure.RateLimited)
                {
                    await WaitForRateLimitAsync(exception, attempt, cancellationToken);
                    continue;
                }

                DeliveredNote? found = await SearchAsync(draft, marker, cancellationToken);
                if (found is not null)
                {
                    await ConfirmAsync(draft, body, found);
                    return found;
                }

                if (attempt >= MaximumTries)
                {
                    throw;
                }
            }
        }
    }

    /// <summary>Returns false when the note is gone or is not ours, so that the caller can create a new one.</summary>
    private async Task<bool> TryEditAsync(
        NoteDraft draft,
        DeliveredNote target,
        string body,
        string marker,
        CancellationToken cancellationToken)
    {
        for (int attempt = 1; ; attempt++)
        {
            GitLabNote? note = await draft.Client.GetNoteAsync(draft.MergeRequest.Iid, target.NoteId, cancellationToken);
            if (note is null || !IsOwnNote(draft.Client, draft.MergeRequest, note, marker))
            {
                logger.LogWarning(
                    "{MergeRequest}: the {Key} note {NoteId} was deleted or is no longer recognizable. A new note replaces it.",
                    draft.MergeRequest,
                    draft.Key,
                    target.NoteId);
                return false;
            }

            if (string.Equals(note.Body.TrimEnd(), body, StringComparison.Ordinal))
            {
                await ConfirmAsync(draft, body, target);
                return true;
            }

            await store.RecordAttemptAsync(draft.MergeRequest, draft.Key, cancellationToken);
            try
            {
                await draft.Client.UpdateNoteAsync(draft.MergeRequest.Iid, target.NoteId, body, cancellationToken);
                await ConfirmAsync(draft, body, target);
                return true;
            }
            catch (GitLabException exception) when (exception.Failure == GitLabFailure.NotFound)
            {
                return false;
            }
            catch (GitLabException exception) when (exception.IsTransient)
            {
                // An edit can be repeated safely. The next round reads the note first, so an edit that did arrive is kept.
                LogRetry(draft, exception, attempt);
                if (exception.Failure == GitLabFailure.RateLimited)
                {
                    await WaitForRateLimitAsync(exception, attempt, cancellationToken);
                    continue;
                }

                if (attempt >= MaximumTries)
                {
                    throw;
                }

                await Task.Delay(EditRetryWait, clock, cancellationToken);
            }
        }
    }

    private async Task<DeliveredNote?> SearchAsync(NoteDraft draft, string marker, CancellationToken cancellationToken)
    {
        foreach (TimeSpan wait in SearchWaits)
        {
            await Task.Delay(wait, clock, cancellationToken);
            DeliveredNote? found = await draft.FindAsync(marker, cancellationToken);
            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    private async Task WaitForRateLimitAsync(GitLabException exception, int attempt, CancellationToken cancellationToken)
    {
        TimeSpan wait = exception.RetryAfter ?? DefaultRateLimitWait;
        if (attempt >= MaximumTries || wait > MaximumRateLimitWait)
        {
            throw exception;
        }

        await Task.Delay(wait, clock, cancellationToken);
    }

    /// <summary>Not cancellable: losing the IDs of a note that exists would cost a search or risk a duplicate.</summary>
    private Task ConfirmAsync(NoteDraft draft, string body, DeliveredNote note) =>
        store.ConfirmAsync(
            draft.MergeRequest,
            draft.Key,
            Hash(body),
            note.DiscussionId,
            note.NoteId,
            CancellationToken.None);

    private void LogRetry(NoteDraft draft, GitLabException exception, int attempt) =>
        logger.LogWarning(
            "Writing {Key} on {MergeRequest} failed ({Failure}, try {Attempt}): {Reason}",
            draft.Key,
            draft.MergeRequest,
            exception.Failure,
            attempt,
            exception.Message);

    private static string Compose(string body, string marker)
    {
        string content = body.Trim();
        if (content.Length > MaximumBodyLength)
        {
            int end = content.LastIndexOf('\n', MaximumBodyLength);
            content = content[..(end > 0 ? end : MaximumBodyLength)] + "\n\nThe rest was left out because of its size.";
        }

        return $"{content}\n\n{marker}";
    }

    private static string Hash(string body) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(body)));

    /// <summary>Finds a bot note by its marker anywhere on the merge request, including inside threads.</summary>
    public static async Task<GitLabNote?> FindNoteAsync(
        IGitLabClient client,
        MergeRequestKey mergeRequest,
        string marker,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<GitLabNote> notes = await client.ListNotesAsync(mergeRequest.Iid, null, cancellationToken);
        return notes.FirstOrDefault(note => IsOwnNote(client, mergeRequest, note, marker));
    }

    /// <summary>True only when the bot wrote the note on this merge request and the marker ends it.</summary>
    public static bool IsOwnNote(IGitLabClient client, MergeRequestKey mergeRequest, GitLabNote note, string marker) =>
        !note.System
        && note.Author?.Id == client.Project.Bot.UserId
        && (note.NoteableIid is null || note.NoteableIid == mergeRequest.Iid)
        && (note.ProjectId is null || note.ProjectId == mergeRequest.ProjectId)
        && PublicationMarker.IsLast(note.Body, marker);
}
