namespace CodeReviewer.Review;

/// <summary>Why a reviewer did not inspect an eligible file.</summary>
internal enum SkipKind
{
    NotRelevantToFocus,
    Unreadable,
    TooLarge,
    NotReached,
    Other
}
