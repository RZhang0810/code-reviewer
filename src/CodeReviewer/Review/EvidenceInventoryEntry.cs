using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>One changed file in the inventory of the complete merge request diff.</summary>
/// <param name="OldPath">Set only when it differs from <paramref name="Path"/>.</param>
/// <param name="ExclusionReason">Why the file is not eligible for review.</param>
/// <param name="InScope">True when this review must cover the file.</param>
/// <param name="OmittedByGitLab">Why GitLab did not show the content, which was then read from Git.</param>
internal sealed record EvidenceInventoryEntry(
    string Path,
    string? OldPath,
    ChangeKind Kind,
    int AddedLines,
    int RemovedLines,
    bool Binary,
    bool Generated,
    bool Eligible,
    string? ExclusionReason,
    bool InScope,
    string? OmittedByGitLab);
