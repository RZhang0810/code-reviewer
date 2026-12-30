namespace CodeReviewer.GitLab.Contracts;

/// <param name="CanMerge">True when the token's user may merge into the target branch.</param>
public sealed record GitLabMergePermission(bool? CanMerge);
