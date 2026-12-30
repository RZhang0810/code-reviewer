namespace CodeReviewer.GitLab.Wire;

internal sealed record WireCommit
{
    public required string Id { get; init; }
    public IReadOnlyList<string>? ParentIds { get; init; }
}
