using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Commands;

/// <summary>
/// Decides whether a comment still has the text it was posted with. This matters because a Maintainer can edit another
/// person's comment, so an edit could put a command under an allowed requester's name.
/// </summary>
/// <remarks>
/// A reply in a resolved thread can have <c>updated_at</c> just before <c>created_at</c> because GitLab marks it
/// resolved before saving it. Reactions, replies and resolution can move <c>updated_at</c> forward without editing
/// the text. Even a slightly later timestamp requires either the exact text already verified by this process or a
/// GraphQL check after reading the REST note.
/// </remarks>
internal sealed class NoteEditGuard(ILogger<NoteEditGuard> logger)
{
    private const int MaxRemembered = 1000;

    private readonly ConcurrentDictionary<(MergeRequestKey MergeRequest, long NoteId), string> _originals = new();

    public async Task<bool> HasOriginalTextAsync(
        IGitLabClient client,
        MergeRequestKey mergeRequest,
        GitLabNote note,
        CancellationToken cancellationToken)
    {
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(note.Body)));
        if (_originals.TryGetValue((mergeRequest, note.Id), out string? original))
        {
            return string.Equals(original, hash, StringComparison.Ordinal);
        }

        if (note.UpdatedAt is not DateTimeOffset updated)
        {
            logger.LogWarning(
                "{MergeRequest}: note {NoteId} has no usable update time and was ignored.",
                mergeRequest,
                note.Id);
            return false;
        }

        try
        {
            if (updated > note.CreatedAt && await client.WasNoteTextEditedAsync(note.Id, cancellationToken))
            {
                return false;
            }
        }
        catch (GitLabException exception) when (!exception.IsTransient)
        {
            logger.LogWarning(
                "{MergeRequest}: ignored note {NoteId} because its edit status could not be verified ({Failure}).",
                mergeRequest,
                note.Id,
                exception.Failure);
            return false;
        }

        Remember(mergeRequest, note.Id, hash);
        return true;
    }

    /// <summary>Drops the remembered text once the command is finished.</summary>
    public void Forget(MergeRequestKey mergeRequest, long noteId) => _originals.TryRemove((mergeRequest, noteId), out _);

    private void Remember(MergeRequestKey mergeRequest, long noteId, string hash)
    {
        if (_originals.Count >= MaxRemembered)
        {
            // Forgotten retries must establish the original text again.
            _originals.Clear();
        }

        _originals[(mergeRequest, noteId)] = hash;
    }
}
