using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>How a requested focus maps to changed files.</summary>
/// <param name="Files">Files the request names. Empty when it describes a behavior that no path matches.</param>
/// <param name="MatchedTerms">Parts of the request that named at least one of the files.</param>
/// <param name="UnmatchedTerms">Path-like parts of the request that name no changed file.</param>
/// <param name="Hints">Files that share a word with the request, which is too weak to limit the scope.</param>
internal sealed record FocusMatch(
    IReadOnlyList<ChangedFile> Files,
    IReadOnlyList<string> MatchedTerms,
    IReadOnlyList<string> UnmatchedTerms,
    IReadOnlyList<ChangedFile> Hints);
