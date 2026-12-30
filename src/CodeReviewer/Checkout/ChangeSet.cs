namespace CodeReviewer.Checkout;

/// <summary>The complete comparison between two pinned commits.</summary>
/// <param name="FromSha">Comparison base.</param>
/// <param name="ToSha">Pinned head.</param>
/// <param name="Files">All changed files, including excluded ones.</param>
/// <param name="HunkLines">Commentable lines by new path (or old path for deleted files).</param>
/// <param name="Gaps">Content that could not be recovered from GitLab or Git.</param>
public sealed record ChangeSet(
    string FromSha,
    string ToSha,
    IReadOnlyList<ChangedFile> Files,
    IReadOnlyDictionary<string, IReadOnlyList<DiffLine>> HunkLines,
    IReadOnlyList<string> Gaps)
{
    public IEnumerable<ChangedFile> EligibleFiles => Files.Where(file => file.Exclusion is null);
}
