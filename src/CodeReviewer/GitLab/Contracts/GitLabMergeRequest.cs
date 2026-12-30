namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabMergeRequest
{
    public required long Iid { get; init; }
    public required long ProjectId { get; init; }
    public long? SourceProjectId { get; init; }
    public long? TargetProjectId { get; init; }
    public required string Title { get; init; }
    public string? Description { get; init; }
    public required string State { get; init; }
    public bool Draft { get; init; }
    public string? SourceBranch { get; init; }
    public required string TargetBranch { get; init; }
    public string? Sha { get; init; }
    public GitLabDiffRefs? DiffRefs { get; init; }
    public string? DetailedMergeStatus { get; init; }
    public bool? HasConflicts { get; init; }
    public bool? BlockingDiscussionsResolved { get; init; }
    public required string WebUrl { get; init; }
    public GitLabUser? Author { get; init; }
    public GitLabPipeline? HeadPipeline { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }

    public bool IsOpen => string.Equals(State, "opened", StringComparison.Ordinal);
}
