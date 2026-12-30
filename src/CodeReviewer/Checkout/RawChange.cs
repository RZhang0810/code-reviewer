namespace CodeReviewer.Checkout;

/// <summary>One changed path as Git reports it, before any review policy applies.</summary>
/// <param name="Status">Git's status letter, such as <c>M</c>, or <c>T</c> when a file became a link or the reverse.</param>
/// <param name="AddedLines">Null together with <paramref name="RemovedLines"/> for a binary file.</param>
/// <param name="ValidName">False when a path is not valid UTF-8 and was read with replacement characters.</param>
internal sealed record RawChange(
    char Status,
    string OldMode,
    string NewMode,
    string OldObjectId,
    string NewObjectId,
    string OldPath,
    string NewPath,
    int? AddedLines,
    int? RemovedLines,
    bool ValidName)
{
    private const char TypeChange = 'T';

    public bool IsBinary => AddedLines is null;
    public bool IsSubmodule => HasMode(TreeEntry.SubmoduleMode);
    public bool IsSymbolicLink => HasMode(TreeEntry.SymbolicLinkMode);

    /// <summary>Git writes a type change as a deletion followed by a creation.</summary>
    public int PatchSections => Status == TypeChange ? 2 : 1;

    public ChangeKind Kind => Status switch
    {
        'A' => ChangeKind.Added,
        'D' => ChangeKind.Deleted,
        'R' => ChangeKind.Renamed,
        'C' => ChangeKind.Copied,
        'M' when OldObjectId == NewObjectId => ChangeKind.ModeChanged,
        _ => ChangeKind.Modified
    };

    private bool HasMode(string mode) => OldMode == mode || NewMode == mode;
}
