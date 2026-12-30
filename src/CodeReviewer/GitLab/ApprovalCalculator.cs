using CodeReviewer.GitLab.Contracts;
using CodeReviewer.GitLab.Wire;

namespace CodeReviewer.GitLab;

/// <summary>Combines the two approval endpoints, which differ by GitLab edition.</summary>
internal static class ApprovalCalculator
{
    /// <summary>
    /// Returns null when neither endpoint returned data. A rule that asks for no approvals does not apply: GitLab
    /// reports the default rule, optional code owners and inactive report checks that way. When a merge request
    /// overrides project rules, GitLab already returns the overriding rules, so they need no special handling.
    /// </summary>
    public static GitLabApprovals? Combine(WireApprovals? approvals, WireApprovalState? state)
    {
        if (approvals is null && state is null)
        {
            return null;
        }

        List<WireApprovalRule> rules = [.. (state?.Rules ?? []).Where(rule => rule.ApprovalsRequired > 0)];
        IReadOnlyList<GitLabUser> approvers = FindApprovers(approvals, rules);
        if (rules.Count > 0)
        {
            return Create(approvals, rules.Sum(rule => rule.ApprovalsRequired ?? 0), rules.Sum(CountMissing), approvers);
        }

        if (approvals?.ApprovalsRequired is { } required and > 0)
        {
            return Create(approvals, required, approvals.ApprovalsLeft ?? required, approvers);
        }

        // Community Edition reports approved = false until someone approves, although it requires no approval.
        bool hasRequirements = approvals?.ApprovalsRequired is not null;
        bool approved = !hasRequirements || approvals?.Approved != false;
        return new GitLabApprovals(approved, 0, 0, approvers, RulesAvailable: false);
    }

    private static GitLabApprovals Create(
        WireApprovals? approvals,
        int required,
        int left,
        IReadOnlyList<GitLabUser> approvers) =>
        new(left == 0 && approvals?.Approved != false, required, left, approvers, RulesAvailable: true);

    private static int CountMissing(WireApprovalRule rule)
    {
        if (rule.Approved == true)
        {
            return 0;
        }

        int missing = (rule.ApprovalsRequired ?? 0) - (rule.ApprovedBy?.Count ?? 0);
        return Math.Max(rule.Approved == false ? 1 : 0, missing);
    }

    private static IReadOnlyList<GitLabUser> FindApprovers(WireApprovals? approvals, List<WireApprovalRule> rules)
    {
        IEnumerable<GitLabUser> users = approvals?.ApprovedBy is { } approvedBy
            ? approvedBy.Select(approval => approval.User).OfType<GitLabUser>()
            : rules.SelectMany(rule => rule.ApprovedBy ?? []);
        return [.. users.DistinctBy(user => user.Id)];
    }
}
