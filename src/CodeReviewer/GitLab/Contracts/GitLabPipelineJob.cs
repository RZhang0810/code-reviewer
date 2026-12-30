namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabPipelineJob(
    long Id,
    string Name,
    string? Stage,
    string Status,
    bool AllowFailure,
    string? FailureReason,
    string? WebUrl);
