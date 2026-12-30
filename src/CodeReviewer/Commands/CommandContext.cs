using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Commands;

/// <summary>One authorized command with the note and merge request as GitLab returned them a moment ago.</summary>
internal sealed record CommandContext(
    ProjectContext Project,
    IGitLabClient Client,
    MergeRequestKey Key,
    GitLabMergeRequest MergeRequest,
    GitLabNote Note,
    GitLabUser Author)
{
    /// <summary>Finds the discussion that contains the command. GitLab may list a brand-new note with a short delay.</summary>
    public GitLabDiscussion FindDiscussion(IReadOnlyList<GitLabDiscussion> discussions) =>
        discussions.FirstOrDefault(discussion => discussion.Notes.Any(note => note.Id == Note.Id))
        ?? throw new CommandNotReadyException("GitLab does not list the comment's discussion yet.");
}
