namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabReaction(long Id, string Name, GitLabUser? User);
