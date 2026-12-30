using CodeReviewer.GitLab;

namespace CodeReviewer.Recovery;

internal static class ReconcileFailure
{
    /// <summary>
    /// True for a failure that every further request of the project would repeat, such as a rejected token or a rate
    /// limit. The cycle stops instead of adding load.
    /// </summary>
    public static bool AffectsWholeProject(Exception exception) =>
        exception is GitLabException { Failure: GitLabFailure.Unauthorized or GitLabFailure.RateLimited };
}
