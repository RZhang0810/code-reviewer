namespace CodeReviewer.Recovery;

/// <summary>Keeps the state of a tracked merge request current without starting a review.</summary>
public interface IMergeRequestRefresher
{
    /// <summary>
    /// Refreshes the summary when GitLab data changed, marks outdated reviews, stops work on a closed merge request and
    /// removes its idle checkout. Does nothing for a merge request this reviewer never worked on.
    /// </summary>
    Task RefreshAsync(ProjectContext project, long iid, CancellationToken cancellationToken);

    /// <summary>Refreshes tracked merge requests affected by a pipeline event. A pipeline IID is never treated as an MR IID.</summary>
    Task RefreshForPipelineAsync(
        ProjectContext project,
        long pipelineId,
        string? commitSha,
        CancellationToken cancellationToken);
}
