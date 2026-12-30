namespace CodeReviewer.Review;

/// <summary>
/// Tells whether two candidates probably describe the same problem. It only selects cases for a second opinion and
/// never merges anything.
/// </summary>
internal static class CandidateSimilarity
{
    private const int LineTolerance = 3;
    private const double RequiredOverlap = 0.35;

    public static bool AreSimilar(CandidateFinding first, CandidateFinding second)
    {
        if (!string.Equals(first.Location.Path, second.Location.Path, StringComparison.Ordinal)
            || !LinesOverlap(first.Location, second.Location))
        {
            return false;
        }

        bool sameSymbol = first.Symbol is not null
            && string.Equals(first.Symbol, second.Symbol, StringComparison.OrdinalIgnoreCase)
            && string.Equals(first.Category, second.Category, StringComparison.Ordinal);
        return sameSymbol || TextSimilarity.Overlap(Describe(first), Describe(second)) >= RequiredOverlap;
    }

    private static string Describe(CandidateFinding candidate) => $"{candidate.Title} {candidate.RootCause}";

    private static bool LinesOverlap(CodeLocation first, CodeLocation second)
    {
        if (first.Side != second.Side)
        {
            return false;
        }

        if (first.StartLine is not int firstStart || second.StartLine is not int secondStart)
        {
            return true;
        }

        int firstEnd = first.EndLine ?? firstStart;
        int secondEnd = second.EndLine ?? secondStart;
        return firstStart <= secondEnd + LineTolerance && secondStart <= firstEnd + LineTolerance;
    }
}
