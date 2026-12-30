using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>
/// Matches a candidate to an earlier issue of the merge request. A strong match is decided here. A weaker one is only a
/// hint for the verifier, whose answer is accepted when it fits the same file or symbol. Lines may have moved, so they
/// only order otherwise equal matches.
/// </summary>
internal sealed class PriorIssueMatcher(IReadOnlyList<Finding> priorIssues, ChangedPathIndex paths)
{
    private const double StrongOverlap = 0.7;
    private const double PossibleOverlap = 0.35;
    private const int NearbyLines = 10;

    public IReadOnlyList<Finding> PriorIssues => priorIssues;

    /// <summary>The earlier issue this candidate continues, or null.</summary>
    public Finding? Resolve(CandidateFinding candidate, string? verifierIssueId)
    {
        Finding? strong = FindBest(candidate, IsStrongMatch);
        if (strong is not null || verifierIssueId is null)
        {
            return strong;
        }

        Finding? named = priorIssues.FirstOrDefault(issue =>
            string.Equals(issue.IssueId, verifierIssueId.Trim(), StringComparison.OrdinalIgnoreCase));
        return named is not null && (HasSamePath(named, candidate) || HasSameSymbol(named, candidate)) ? named : null;
    }

    /// <summary>An earlier issue worth checking by the verifier, or null.</summary>
    public Finding? FindHint(CandidateFinding candidate) =>
        FindBest(candidate, IsStrongMatch) ?? FindBest(candidate, IsPossibleMatch);

    private Finding? FindBest(CandidateFinding candidate, Func<Finding, CandidateFinding, bool> matches) =>
        priorIssues
            .Where(issue => matches(issue, candidate))
            .OrderByDescending(issue => TextSimilarity.Overlap(issue.RootCause, candidate.RootCause))
            .ThenBy(issue => GetLineDistance(issue, candidate))
            .ThenBy(issue => issue.IssueId, StringComparer.Ordinal)
            .FirstOrDefault();

    private bool IsStrongMatch(Finding issue, CandidateFinding candidate)
    {
        bool sameCause = string.Equals(
            issue.NormalizedRootCause,
            FindingIdentity.NormalizeRootCause(candidate.RootCause),
            StringComparison.Ordinal);
        if (HasSamePath(issue, candidate))
        {
            return sameCause
                || (HasSameSymbol(issue, candidate)
                    && TextSimilarity.Overlap(issue.RootCause, candidate.RootCause) >= StrongOverlap);
        }

        return sameCause && HasSameSymbol(issue, candidate);
    }

    private bool IsPossibleMatch(Finding issue, CandidateFinding candidate)
    {
        bool sameSymbol = HasSameSymbol(issue, candidate);
        double overlap = TextSimilarity.Overlap(issue.RootCause, candidate.RootCause);
        return HasSamePath(issue, candidate)
            ? sameSymbol || overlap >= PossibleOverlap || GetLineDistance(issue, candidate) <= NearbyLines
            : sameSymbol && overlap >= PossibleOverlap;
    }

    /// <summary>Compares the current and former names on both sides, so a rename keeps the identity.</summary>
    private bool HasSamePath(Finding issue, CandidateFinding candidate)
    {
        CodeLocation current = candidate.Location;
        if (IsOneOf(issue.Location, current.NewPath))
        {
            return true;
        }

        // The old path of a copy is another file that still exists.
        if (!paths.IsCopied(current.NewPath) && IsOneOf(issue.Location, current.OldPath))
        {
            return true;
        }

        // A file added and then renamed by the merge request shows its earlier name only in the newer comparison.
        return paths.TryFindChanged(issue.Location.NewPath, out ChangedFile? file)
            && string.Equals(file.NewPath, current.NewPath, StringComparison.Ordinal);
    }

    private static bool IsOneOf(CodeLocation location, string path) =>
        path.Length > 0
        && (string.Equals(location.NewPath, path, StringComparison.Ordinal)
            || string.Equals(location.OldPath, path, StringComparison.Ordinal));

    private static bool HasSameSymbol(Finding issue, CandidateFinding candidate) =>
        !string.IsNullOrWhiteSpace(issue.Symbol)
        && string.Equals(issue.Symbol, candidate.Symbol, StringComparison.OrdinalIgnoreCase);

    private static int GetLineDistance(Finding issue, CandidateFinding candidate) =>
        issue.Location.StartLine is int first && candidate.Location.StartLine is int second
            ? Math.Abs(first - second)
            : int.MaxValue;
}
