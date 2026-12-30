namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabDiffRefs(string? BaseSha, string? StartSha, string? HeadSha);
