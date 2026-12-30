namespace CodeReviewer.GitLab.Wire;

/// <summary>
/// The <c>approvals</c> endpoint. Community Edition returns only <c>approved</c> and <c>approved_by</c>, so the counts
/// are missing there.
/// </summary>
internal sealed record WireApprovals
{
    public bool? Approved { get; init; }
    public int? ApprovalsRequired { get; init; }
    public int? ApprovalsLeft { get; init; }
    public IReadOnlyList<WireApproval>? ApprovedBy { get; init; }
}
