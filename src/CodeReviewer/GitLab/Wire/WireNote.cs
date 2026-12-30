using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.GitLab.Wire;

/// <summary>A note as GitLab sends it. Older versions report an internal note only as <c>confidential</c>.</summary>
internal sealed record WireNote
{
    public required long Id { get; init; }
    public string? Body { get; init; }
    public GitLabUser? Author { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public bool System { get; init; }
    public bool Internal { get; init; }
    public bool Confidential { get; init; }
    public string? NoteableType { get; init; }
    public long? NoteableIid { get; init; }
    public long? ProjectId { get; init; }
    public bool Resolvable { get; init; }
    public bool Resolved { get; init; }
    public GitLabUser? ResolvedBy { get; init; }
    public GitLabPosition? Position { get; init; }

    public GitLabNote ToNote() => new()
    {
        Id = Id,
        Body = Body ?? string.Empty,
        Author = Author,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt,
        System = System,
        Internal = Internal || Confidential,
        NoteableType = NoteableType,
        NoteableIid = NoteableIid,
        ProjectId = ProjectId,
        Resolvable = Resolvable,
        Resolved = Resolved,
        ResolvedBy = ResolvedBy,
        Position = Position
    };
}
