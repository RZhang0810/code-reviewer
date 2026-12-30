namespace CodeReviewer.GitLab.Contracts;

/// <summary>Approval data from the approvals and approval state endpoints.</summary>
/// <param name="RulesAvailable">True when applicable rules were returned, so <paramref name="ApprovalsLeft"/> is authoritative.</param>
public sealed record GitLabApprovals(
    bool Approved,
    int ApprovalsRequired,
    int ApprovalsLeft,
    IReadOnlyList<GitLabUser> ApprovedBy,
    bool RulesAvailable)
{
    /// <summary>Rule-specific approvers may omit optional approvals. Only the full list establishes absence.</summary>
    public bool HasApproverList { get; init; }
}
