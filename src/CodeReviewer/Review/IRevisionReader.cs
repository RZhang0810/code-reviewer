using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Review;

/// <summary>Reads the current merge request together with its exact diff identity.</summary>
public interface IRevisionReader
{
    /// <summary>
    /// Returns the merge request and its newest collected diff version. Retries briefly while GitLab is still computing.
    /// The revision is null when it is still unavailable or when the version and the merge request's head disagree.
    /// </summary>
    Task<(GitLabMergeRequest MergeRequest, RevisionIdentity? Revision)> ReadAsync(
        ProjectContext project,
        long iid,
        CancellationToken cancellationToken);
}
