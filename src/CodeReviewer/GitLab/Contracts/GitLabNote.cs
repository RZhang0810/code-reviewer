namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabNote
{
    public required long Id { get; init; }
    public required string Body { get; init; }
    public GitLabUser? Author { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public bool System { get; init; }

    /// <summary>True for internal notes. GitLab also reports these as confidential on older versions.</summary>
    public bool Internal { get; init; }
    public string? NoteableType { get; init; }
    public long? NoteableIid { get; init; }
    public long? ProjectId { get; init; }
    public bool Resolvable { get; init; }
    public bool Resolved { get; init; }
    public GitLabUser? ResolvedBy { get; init; }
    public GitLabPosition? Position { get; init; }
}
