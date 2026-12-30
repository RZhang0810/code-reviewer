namespace CodeReviewer.Domain;

/// <summary>Files covered by every completed reviewer compared with the files eligible for review.</summary>
public sealed record ReviewCoverage(
    int EligibleFiles,
    int ReviewedFiles,
    IReadOnlyList<string> MissingFiles,
    IReadOnlyList<SkippedFile> Excluded,
    IReadOnlyList<string> Gaps)
{
    /// <summary>True when nothing eligible is missing and no unexpected gap was recorded.</summary>
    public bool IsComplete => MissingFiles.Count == 0 && Gaps.Count == 0;
}
