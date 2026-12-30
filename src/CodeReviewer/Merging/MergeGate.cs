using CodeReviewer.GitLab.Contracts;
using CodeReviewer.Persistence;
using CodeReviewer.Publication;

namespace CodeReviewer.Merging;

/// <summary>
/// The fixed checks before a merge. They are pure code, run before and after the final check, and alone decide that a
/// merge is allowed. Missing data always means no.
/// </summary>
internal static class MergeGate
{
    private const string NeverSquash = "never";

    /// <summary>Returns why the merge has to wait, or null when every check passes.</summary>
    public static string? FindHold(MergeInput input)
    {
        if (input.ActiveJob is not null)
        {
            return "a review is running";
        }

        // The review's own verdict includes the state of the merge request, so the more exact reason comes first.
        MergeRequestSnapshot snapshot = input.Facts.Snapshot;
        return FindMergeRequestProblem(snapshot)
            ?? FindReviewProblem(input, snapshot)
            ?? FindPermissionProblem(input.Facts.MergeRequest, input.Facts.Settings);
    }

    /// <summary>The approval must be this application's own, still valid, and belong to the current revision.</summary>
    private static string? FindReviewProblem(MergeInput input, MergeRequestSnapshot snapshot)
    {
        if (input.Decision is not { JobId: not null, Hold: null, Invalidated: false })
        {
            return "the review does not allow it";
        }

        if (!input.Decision.MergeEnabled)
        {
            return "a new review is needed, because automatic merging was off during the last one";
        }

        bool approved = input.Approval is { State: ApprovalState.Approved } approval
            && snapshot.Revision is { } revision
            && approval.Revision == revision
            && input.Facts.ApprovedByBot == true;
        return approved ? null : "the bot's approval is missing";
    }

    private static string? FindMergeRequestProblem(MergeRequestSnapshot snapshot)
    {
        if (!snapshot.IsOpen)
        {
            return "the merge request is not open";
        }

        if (snapshot.Draft)
        {
            return "the merge request is a draft";
        }

        if (snapshot.Unavailable.Count > 0)
        {
            return "GitLab did not provide all data";
        }

        if (snapshot.HasConflicts != false)
        {
            return snapshot.HasConflicts == true ? "there are conflicts" : "GitLab is still checking for conflicts";
        }

        if (snapshot.OpenDiscussions > 0)
        {
            return snapshot.OpenDiscussions == 1 ? "1 thread is open" : $"{snapshot.OpenDiscussions} threads are open";
        }

        if (FindPipelineProblem(snapshot.Ci) is { } pipeline)
        {
            return pipeline;
        }

        if (snapshot.Approvals is not { Available: true, Satisfied: true })
        {
            return "required approvals are missing";
        }

        return snapshot.DetailedMergeStatus == MergeStatusRules.Mergeable ? null : "GitLab does not report it as mergeable";
    }

    /// <summary>
    /// A pipeline that exists has to pass, also when the project does not require one. Only a project that is configured
    /// without CI may have none.
    /// </summary>
    private static string? FindPipelineProblem(CiSnapshot ci) => ci.State switch
    {
        CiState.Passed => null,
        CiState.NotRequired when ci.PipelineId is null => null,
        CiState.Pending => "the pipeline has not finished",
        CiState.Failed => "the pipeline failed",
        CiState.Missing => "there is no pipeline for this commit",
        _ => "the pipeline could not be confirmed"
    };

    private static string? FindPermissionProblem(GitLabMergeRequest mergeRequest, GitLabProject? project)
    {
        if (mergeRequest.User?.CanMerge != true)
        {
            return "the bot may not merge into this branch";
        }

        // GitLab would silently merge without squashing when the project forbids it.
        if (project?.SquashOption is not { Length: > 0 } squash || squash == NeverSquash)
        {
            return "the project does not allow squashing";
        }

        return project.MergeTrainsEnabled == true ? "the project uses merge trains" : null;
    }
}
