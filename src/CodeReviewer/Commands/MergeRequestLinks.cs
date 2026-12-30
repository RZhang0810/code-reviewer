using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;

namespace CodeReviewer.Commands;

/// <summary>Links to comments, built from the merge request address that the authenticated GitLab API returned.</summary>
internal static class MergeRequestLinks
{
    /// <summary>Returns a Markdown link, or only the label when the address is unusable. The label must be safe Markdown.</summary>
    public static string ToNote(GitLabMergeRequest mergeRequest, long noteId, string label)
    {
        if (!Uri.TryCreate(mergeRequest.WebUrl, UriKind.Absolute, out Uri? address)
            || address.Scheme is not ("https" or "http"))
        {
            return label;
        }

        string url = address.GetLeftPart(UriPartial.Path).Replace("(", "%28").Replace(")", "%29");
        return $"[{label}]({url}#note_{noteId})";
    }

    /// <summary>Links to the bot's Code Review summary, or returns null when it was not published yet.</summary>
    public static async Task<string?> FindSummaryAsync(
        IPublicationStore publications,
        MergeRequestKey key,
        GitLabMergeRequest mergeRequest,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<PublicationIntent> intents = await publications.ListAsync(key, cancellationToken);
        long? noteId = intents.FirstOrDefault(intent => intent.Kind == PublicationKind.Summary)?.NoteId;
        return noteId is long id ? ToNote(mergeRequest, id, "Code Review summary") : null;
    }
}
