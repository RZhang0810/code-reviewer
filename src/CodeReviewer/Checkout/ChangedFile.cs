namespace CodeReviewer.Checkout;

/// <summary>One changed file, taken from Git at the pinned commits.</summary>
/// <param name="Exclusion">Why the file is not eligible for review, for example a binary. Null when it is eligible.</param>
public sealed record ChangedFile(
    string NewPath,
    string OldPath,
    ChangeKind Kind,
    int AddedLines,
    int RemovedLines,
    bool Binary,
    bool Generated,
    string? Exclusion)
{
    /// <summary>The path to show: the new path, or the old path of a deleted file.</summary>
    public string Path => Kind == ChangeKind.Deleted ? OldPath : NewPath;
}
