using CodeReviewer.GitLab;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Review;

/// <summary>Stops a review when its merge request closed or no longer has the pinned diff identity.</summary>
internal sealed class CurrentRevisionGuard(IRevisionReader revisions, ILogger<CurrentRevisionGuard> logger)
{
    /// <summary>Returns the matching merge request for CI evidence. An unavailable revision does not stop verification.</summary>
    public async Task<GitLabMergeRequest?> CheckEarlyAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        try
        {
            return await CompareAsync(context, cancellationToken);
        }
        catch (GitLabException exception)
        {
            logger.LogWarning(
                "{Project} !{Iid}: the revision could not be checked before verification: {Reason}",
                context.Project.Alias,
                context.MergeRequest.Iid,
                exception.Message);
            return null;
        }
    }

    /// <summary>The required check before publication. Nothing is published unless the revision is confirmed.</summary>
    public async Task EnsureCurrentAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        bool confirmed;
        try
        {
            confirmed = await CompareAsync(context, cancellationToken) is not null;
        }
        catch (GitLabException exception)
        {
            throw new ReviewFailedException(
                "GitLab could not confirm the merge request revision before publication.",
                exception.IsTransient,
                exception);
        }

        if (!confirmed)
        {
            throw new ReviewFailedException(
                "GitLab did not return a stable diff identity before publication.",
                retryable: true);
        }
    }

    /// <summary>Returns null when GitLab has not collected the diff yet although the head is unchanged.</summary>
    private async Task<GitLabMergeRequest?> CompareAsync(ReviewContext context, CancellationToken cancellationToken)
    {
        (GitLabMergeRequest mergeRequest, RevisionIdentity? current) = await revisions.ReadAsync(
            context.Project,
            context.MergeRequest.Iid,
            cancellationToken);
        if (!mergeRequest.IsOpen)
        {
            throw new ReviewSupersededException("The merge request is no longer open.", mergeRequestOpen: false);
        }

        if (current == context.Revision)
        {
            return mergeRequest;
        }

        bool sameHead = string.Equals(mergeRequest.Sha, context.Revision.HeadSha, StringComparison.OrdinalIgnoreCase)
            && string.Equals(mergeRequest.TargetBranch, context.Revision.TargetBranch, StringComparison.Ordinal);
        return current is null && sameHead
            ? null
            : throw new ReviewSupersededException(
                "The merge request changed while the review was running.",
                mergeRequestOpen: true);
    }
}
