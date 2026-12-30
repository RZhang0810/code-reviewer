namespace CodeReviewer.GitLab;

/// <param name="Next">The request for the following page, or null on the last page.</param>
internal sealed record GitLabPage<T>(IReadOnlyList<T> Items, GitLabRequest? Next);
