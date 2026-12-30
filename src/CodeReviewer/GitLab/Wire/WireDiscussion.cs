using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.GitLab.Wire;

internal sealed record WireDiscussion
{
    public required string Id { get; init; }
    public bool IndividualNote { get; init; }
    public IReadOnlyList<WireNote>? Notes { get; init; }

    public GitLabDiscussion ToDiscussion() => new()
    {
        Id = Id,
        IndividualNote = IndividualNote,
        Notes = [.. (Notes ?? []).Select(note => note.ToNote())]
    };
}
