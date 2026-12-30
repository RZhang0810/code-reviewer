using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Publication;

/// <summary>Matches a pipeline to the exact merge request revision and judges it against the project's CI policy.</summary>
public interface ICiEvaluator
{
    /// <summary>An ambiguous, inaccessible or stale pipeline is Unknown. An unrelated branch pipeline is never accepted.</summary>
    Task<CiSnapshot> EvaluateAsync(
        IGitLabClient client,
        GitLabMergeRequest mergeRequest,
        RevisionIdentity revision,
        GitLabProject project,
        CancellationToken cancellationToken);
}
