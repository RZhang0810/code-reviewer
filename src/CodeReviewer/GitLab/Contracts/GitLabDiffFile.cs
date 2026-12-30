namespace CodeReviewer.GitLab.Contracts;

public sealed record GitLabDiffFile
{
    public required string OldPath { get; init; }
    public required string NewPath { get; init; }
    public string? Diff { get; init; }
    public bool NewFile { get; init; }
    public bool RenamedFile { get; init; }
    public bool DeletedFile { get; init; }
    public bool? GeneratedFile { get; init; }
    public bool Collapsed { get; init; }
    public bool TooLarge { get; init; }
}
