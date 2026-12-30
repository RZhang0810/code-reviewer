namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabDiscussion
{
    public required string Id { get; init; }
    public bool IndividualNote { get; init; }
    public required IReadOnlyList<GitLabNote> Notes { get; init; }

    public bool IsResolvable => Notes.Any(note => note.Resolvable);
    public bool IsUnresolved => Notes.Any(note => note.Resolvable && !note.Resolved);
}
