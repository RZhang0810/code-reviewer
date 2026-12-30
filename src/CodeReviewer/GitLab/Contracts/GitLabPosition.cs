namespace CodeReviewer.GitLab.Contracts;

/// <summary>The diff position stored on an existing note.</summary>
public sealed record GitLabPosition
{
    public string? BaseSha { get; init; }
    public string? StartSha { get; init; }
    public string? HeadSha { get; init; }
    public string? OldPath { get; init; }
    public string? NewPath { get; init; }
    public int? OldLine { get; init; }
    public int? NewLine { get; init; }
}
