using System.Text.RegularExpressions;

namespace CodeReviewer.Review;

/// <summary>A simple, deterministic comparison of short technical descriptions.</summary>
internal static partial class TextSimilarity
{
    private const int MinimumWords = 4;

    private static readonly HashSet<string> CommonWords = new(StringComparer.Ordinal)
    {
        "the", "and", "for", "are", "but", "not", "that", "this", "with", "from", "into", "when", "then", "than", "can",
        "does", "has", "have", "its", "was", "will", "which", "while", "because", "code", "method", "value", "change"
    };

    /// <summary>The share of the shorter text's distinct words that the other text also contains, from 0 to 1.</summary>
    public static double Overlap(string first, string second)
    {
        HashSet<string> firstWords = GetWords(first);
        HashSet<string> secondWords = GetWords(second);
        int smaller = Math.Min(firstWords.Count, secondWords.Count);
        if (smaller < MinimumWords)
        {
            return smaller > 0 && firstWords.SetEquals(secondWords) ? 1 : 0;
        }

        return (double)firstWords.Count(secondWords.Contains) / smaller;
    }

    private static HashSet<string> GetWords(string text) =>
        Word().Matches(text)
            .Select(match => match.Value.ToLowerInvariant())
            .Where(word => !CommonWords.Contains(word))
            .ToHashSet(StringComparer.Ordinal);

    [GeneratedRegex(@"[\p{L}\p{N}_]{3,}", RegexOptions.CultureInvariant)]
    private static partial Regex Word();
}
