namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabUser(long Id, string Username, string? Name, string? State, bool Bot = false);
