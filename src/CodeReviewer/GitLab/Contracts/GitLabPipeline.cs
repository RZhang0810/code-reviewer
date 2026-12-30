namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabPipeline
{
    public required long Id { get; init; }
    public long? Iid { get; init; }
    public long? ProjectId { get; init; }
    public required string Sha { get; init; }
    public string? Ref { get; init; }
    public required string Status { get; init; }

    /// <summary>For example <c>merge_request_event</c> or <c>push</c>.</summary>
    public string? Source { get; init; }
    public string? WebUrl { get; init; }
    public DateTimeOffset? CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
}
