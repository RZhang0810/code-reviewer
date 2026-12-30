namespace CodeReviewer.GitLab.Contracts;

/// <summary>Approval data from the approvals and approval state endpoints.</summary>
/// <param name="RulesAvailable">True when applicable rules were returned, so <paramref name="ApprovalsLeft"/> is authoritative.</param>
public sealed record GitLabApprovals(
    bool Approved,
    int ApprovalsRequired,
    int ApprovalsLeft,
    IReadOnlyList<GitLabUser> ApprovedBy,
    bool RulesAvailable);
