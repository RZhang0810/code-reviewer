using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.GitLab.Wire;

internal sealed record WireApprovalRule
{
    public int? ApprovalsRequired { get; init; }

    /// <summary>GitLab's own verdict. It is also true for a rule nobody can approve, when GitLab lets it pass.</summary>
    public bool? Approved { get; init; }
    public IReadOnlyList<GitLabUser>? ApprovedBy { get; init; }
}
