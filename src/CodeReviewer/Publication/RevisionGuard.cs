using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Review;

namespace CodeReviewer.Publication;

/// <summary>Stops publication when the reviewed revision is no longer the merge request's current one.</summary>
internal sealed class RevisionGuard(IRevisionReader revisions)
{
    public async Task EnsureCurrentAsync(
        ProjectContext project,
        MergeRequestKey mergeRequest,
        RevisionIdentity reviewed,
        CancellationToken cancellationToken)
    {
        (GitLabMergeRequest current, RevisionIdentity? revision) =
            await revisions.ReadAsync(project, mergeRequest.Iid, cancellationToken);
        EnsureCurrent(current, revision, reviewed);
    }

    public static void EnsureCurrent(GitLabMergeRequest mergeRequest, RevisionIdentity? current, RevisionIdentity reviewed)
    {
        if (!mergeRequest.IsOpen)
        {
            throw new ReviewSupersededException("The merge request is no longer open.", mergeRequestOpen: false);
        }

        if (current == reviewed)
        {
            return;
        }

        bool sameSource = (mergeRequest.Sha is null
                || string.Equals(mergeRequest.Sha, reviewed.HeadSha, StringComparison.OrdinalIgnoreCase))
            && string.Equals(mergeRequest.TargetBranch, reviewed.TargetBranch, StringComparison.Ordinal);
        if (current is null && sameSource)
        {
            // Nothing shows a change, but the diff identity could not be confirmed. Publishing now would be a guess.
            throw new ReviewFailedException("GitLab did not confirm the current revision of the merge request.", retryable: true);
        }

        throw new ReviewSupersededException("The merge request changed after this review started.", mergeRequestOpen: true);
    }
}
