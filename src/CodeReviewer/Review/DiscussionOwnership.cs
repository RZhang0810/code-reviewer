using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;

namespace CodeReviewer.Review;

/// <summary>
/// Recognizes this reviewer's own comments by saved note ID or hidden marker plus bot author. A matching bot account
/// alone proves nothing, because an older reviewer may have used the same account.
/// </summary>
internal sealed class DiscussionOwnership
{
    private readonly long _botUserId;
    private readonly IReadOnlyList<PublicationIntent> _publications;
    private readonly Dictionary<string, Finding> _byDiscussion = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Finding> _byIssueId = new(StringComparer.Ordinal);

    public DiscussionOwnership(
        BotIdentity bot,
        IReadOnlyList<PublicationIntent> publications,
        IReadOnlyList<Finding> findings)
    {
        _botUserId = bot.UserId;
        _publications = publications;
        foreach (Finding finding in findings)
        {
            _byIssueId[finding.IssueId] = finding;
            if (finding.DiscussionId is not null)
            {
                _byDiscussion[finding.DiscussionId] = finding;
            }
        }
    }

    public bool IsBot(GitLabUser? user) => user?.Id == _botUserId;

    /// <summary>What kind of comment of this reviewer the note is, or null when it is not one.</summary>
    public PublicationKind? KindOf(GitLabNote note) => FindIntent(note)?.Kind;

    /// <summary>Returns the finding that a discussion carries, or null for any other discussion.</summary>
    public Finding? FindingOf(GitLabDiscussion discussion)
    {
        if (_byDiscussion.TryGetValue(discussion.Id, out Finding? finding))
        {
            return finding;
        }

        // The discussion ID can be missing after an interrupted publication. The intent key still names the issue.
        PublicationIntent? intent = discussion.Notes.Count > 0 ? FindIntent(discussion.Notes[0]) : null;
        return intent is { Kind: PublicationKind.Finding }
            ? _byIssueId.GetValueOrDefault(intent.Key[(intent.Key.IndexOf(':') + 1)..])
            : null;
    }

    private PublicationIntent? FindIntent(GitLabNote note)
    {
        if (!IsBot(note.Author))
        {
            return null;
        }

        return _publications.FirstOrDefault(intent => intent.NoteId == note.Id)
            ?? _publications.FirstOrDefault(intent =>
                intent.Marker.Length > 0 && note.Body.Contains(intent.Marker, StringComparison.Ordinal));
    }
}
