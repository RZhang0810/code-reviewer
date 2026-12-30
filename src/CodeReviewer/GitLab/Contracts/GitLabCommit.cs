namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabCommit(string Id, string? Title, string? Message, string? AuthorName, DateTimeOffset? AuthoredDate);
