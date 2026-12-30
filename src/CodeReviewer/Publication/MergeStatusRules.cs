using System.Diagnostics.CodeAnalysis;

namespace CodeReviewer.Publication;

/// <summary>
/// Meaning of each documented <c>detailed_merge_status</c> value, including the names that older GitLab versions use.
/// GitLab reports only the first check that does not pass, so other conditions are always judged from their own data.
/// </summary>
internal static class MergeStatusRules
{
    public const string Mergeable = "mergeable";

    private static readonly Dictionary<string, (RecommendationKind Kind, string Text)> Rules = new(StringComparer.Ordinal)
    {
        [Mergeable] = (RecommendationKind.Ready, "GitLab reports that the merge request can be merged."),

        ["conflict"] = (RecommendationKind.Blocked, "The source and target branches have conflicts."),
        ["broken_status"] = (RecommendationKind.Blocked, "The source branch cannot be merged into the target branch."),
        ["commits_status"] = (RecommendationKind.Blocked, "The source branch is missing or has no commits."),
        ["need_rebase"] = (RecommendationKind.Blocked, "The source branch must be rebased."),
        ["not_open"] = (RecommendationKind.Blocked, "The merge request is not open."),
        ["merge_request_blocked"] = (RecommendationKind.Blocked, "Another merge request blocks this one."),
        ["blocked_status"] = (RecommendationKind.Blocked, "Another merge request blocks this one."),
        ["requested_changes"] = (RecommendationKind.Blocked, "A reviewer requested changes."),
        ["jira_association_missing"] = (RecommendationKind.Blocked, "The title or description must reference a Jira issue."),
        ["title_regex"] = (RecommendationKind.Blocked, "The title does not match the format that the project requires."),
        ["security_policy_violations"] = (RecommendationKind.Blocked, "A security policy is violated."),
        ["policies_denied"] = (RecommendationKind.Blocked, "A security policy is violated."),
        ["locked_paths"] = (RecommendationKind.Blocked, "Another user locked a changed path."),
        ["locked_lfs_files"] = (RecommendationKind.Blocked, "Another user locked a changed LFS file."),

        ["checking"] = (RecommendationKind.Pending, "GitLab is still checking whether the branches can be merged."),
        ["unchecked"] = (RecommendationKind.Pending, "GitLab has not checked yet whether the branches can be merged."),
        ["preparing"] = (RecommendationKind.Pending, "GitLab is still preparing the diff."),
        ["approvals_syncing"] = (RecommendationKind.Pending, "GitLab is still updating the approvals."),
        ["not_approved"] = (RecommendationKind.Pending, "A required approval is missing."),
        ["discussions_not_resolved"] = (RecommendationKind.Pending, "Open discussions must be resolved."),
        ["draft_status"] = (RecommendationKind.Pending, "The merge request is a draft."),
        ["merge_time"] = (RecommendationKind.Pending, "The merge request may only be merged after a set time."),
        ["ci_still_running"] = (RecommendationKind.Pending, "A required pipeline is still running."),

        // GitLab does not say whether these are still running or failed. A failed pipeline is judged from its own data.
        ["ci_must_pass"] = (RecommendationKind.Pending, "GitLab requires a successful pipeline."),
        ["security_policy_pipeline_check"] = (RecommendationKind.Pending, "A security policy requires every pipeline to succeed."),
        ["status_checks_must_pass"] = (RecommendationKind.Pending, "External status checks have not passed."),
        ["external_status_checks"] = (RecommendationKind.Pending, "External status checks have not passed.")
    };

    /// <summary>Returns false for a value this version does not know, which is never treated as mergeable.</summary>
    public static bool TryGet(string status, [NotNullWhen(true)] out string? text, out RecommendationKind kind)
    {
        bool known = Rules.TryGetValue(status, out (RecommendationKind Kind, string Text) rule);
        text = known ? rule.Text : null;
        kind = known ? rule.Kind : RecommendationKind.Inconclusive;
        return known;
    }
}
