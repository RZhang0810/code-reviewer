namespace CodeReviewer.Domain;

/// <summary>A location in the reviewed diff. Lines are 1-based and inclusive; null means the whole file.</summary>
public sealed record CodeLocation(
    string NewPath,
    string OldPath,
    DiffSide Side,
    int? StartLine,
    int? EndLine)
{
    /// <summary>The path on the side the finding points to.</summary>
    public string Path => Side == DiffSide.New ? NewPath : OldPath;
}
