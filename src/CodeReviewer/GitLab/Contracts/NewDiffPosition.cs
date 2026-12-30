namespace CodeReviewer.GitLab.Contracts;

/// <summary>A text position for a new inline discussion. Exactly one or both line numbers are set, following GitLab's rules.</summary>
public sealed record NewDiffPosition(
    string BaseSha,
    string StartSha,
    string HeadSha,
    string OldPath,
    string NewPath,
    int? OldLine,
    int? NewLine);
