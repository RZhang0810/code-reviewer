using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Publication;

namespace CodeReviewer.Merging;

/// <summary>
/// The merge request as the final check sees it: its texts, labels, state and what people wrote. It holds no code and
/// no diff. The bot's own notes and GitLab's system notes are left out.
/// </summary>
internal sealed class MergeSubject
{
    /// <summary>Together with the description. A longer conversation is not cut, because the cut part could matter.</summary>
    private const int MaximumLength = 150_000;

    private readonly MergeRequestFacts _facts;
    private readonly (GitLabNote Note, bool IsOpenThread)[] _comments;

    public MergeSubject(MergeRequestFacts facts, IReadOnlyList<GitLabDiscussion> discussions, long botUserId)
    {
        _facts = facts;
        _comments =
        [
            .. discussions
                .SelectMany(thread => thread.Notes.Select(note => (Note: note, IsOpenThread: thread.IsUnresolved)))
                .Where(entry => !entry.Note.System && entry.Note.Author?.Id != botUserId)
                .OrderBy(entry => entry.Note.Id)
        ];
        Comments = DescribeComments();
        Facts = DescribeFacts();
        Fingerprint = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(
            string.Join('\0', Facts, facts.MergeRequest.Title, facts.MergeRequest.Description, Comments))));
    }

    /// <summary>Values that the application read itself.</summary>
    public string Facts { get; }

    public string Comments { get; }

    /// <summary>Changes with everything that the final check sees.</summary>
    public string Fingerprint { get; }

    public bool IsTooLong => Comments.Length + (_facts.MergeRequest.Description?.Length ?? 0) > MaximumLength;

    /// <summary>Only a comment that everybody on the merge request can see may be linked.</summary>
    public long? FindPublicNote(long? noteId) =>
        _comments.Any(entry => entry.Note.Id == noteId && !entry.Note.Internal) ? noteId : null;

    private string DescribeFacts()
    {
        MergeRequestSnapshot snapshot = _facts.Snapshot;
        GitLabMergeRequest mergeRequest = _facts.MergeRequest;
        return string.Join('\n',
        [
            $"Merge request: !{mergeRequest.Iid}",
            $"Head commit: {snapshot.Revision?.HeadSha}",
            $"Target branch: {mergeRequest.TargetBranch}",
            $"Labels: {(mergeRequest.Labels is { Count: > 0 } labels ? string.Join(", ", labels) : "none")}",
            $"Pipeline: {snapshot.Ci.State}, {snapshot.Ci.PipelineId?.ToString(CultureInfo.InvariantCulture) ?? "none"}",
            $"Approved by: {string.Join(", ", snapshot.Approvals.ApprovedBy)}",
            $"Open threads: {snapshot.OpenDiscussions}"
        ]);
    }

    /// <summary>The text of a comment is quoted line by line, so it cannot pretend to be another comment.</summary>
    private string DescribeComments()
    {
        StringBuilder text = new();
        foreach ((GitLabNote note, bool isOpenThread) in _comments)
        {
            string time = note.CreatedAt.UtcDateTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            string state = isOpenThread ? "open thread" : note.Resolvable ? "resolved thread" : "comment";
            text.Append(CultureInfo.InvariantCulture, $"Note {note.Id} by @{note.Author?.Username} at {time} UTC, {state}\n");
            foreach (string line in note.Body.ReplaceLineEndings("\n").Split('\n'))
            {
                text.Append("| ").Append(line).Append('\n');
            }
        }

        return text.ToString();
    }
}
