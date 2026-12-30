namespace CodeReviewer.GitLab.Wire;

/// <summary>The <c>approval_state</c> endpoint, which returns the rules that apply to the merge request.</summary>
internal sealed record WireApprovalState
{
    public IReadOnlyList<WireApprovalRule>? Rules { get; init; }
}
