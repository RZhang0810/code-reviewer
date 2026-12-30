using System.Text.RegularExpressions;

namespace CodeReviewer.Models;

/// <summary>Decides whether the model a CLI reports is the requested one, so a substitution is never missed.</summary>
internal static partial class ModelIdentity
{
    private const string LongContextSuffix = "[1m]";

    /// <summary>
    /// Accepts the same ID, a dated release of it, the model behind a version-free alias such as <c>opus</c>, and a
    /// display label such as <c>Gemini Neon (High)</c>. <c>claude-opus-5</c> and <c>claude-opus-5-6</c> are different.
    /// </summary>
    public static bool IsSame(string requested, string reported)
    {
        string expected = RemoveContextSuffix(requested);
        string actual = RemoveContextSuffix(reported);
        if (actual.StartsWith(expected, StringComparison.OrdinalIgnoreCase)
            && ReleaseSuffix().IsMatch(actual[expected.Length..]))
        {
            return true;
        }

        if (actual.Contains(' ', StringComparison.Ordinal))
        {
            return GetWords(actual).IsSubsetOf(GetWords(expected));
        }

        bool isAlias = !expected.Any(char.IsAsciiDigit);
        return isAlias && GetWords(expected).IsSubsetOf(GetWords(actual));
    }

    /// <summary>True when the reported model name includes the effort, as in <c>gemini-4-neon-xhigh</c>.</summary>
    public static bool NamesEffort(string reported, string effort) =>
        GetWords(reported).Contains(effort.ToLowerInvariant());

    private static string RemoveContextSuffix(string model)
    {
        string trimmed = model.Trim();
        return trimmed.EndsWith(LongContextSuffix, StringComparison.OrdinalIgnoreCase)
            ? trimmed[..^LongContextSuffix.Length]
            : trimmed;
    }

    private static HashSet<string> GetWords(string text)
    {
        // Labels spell the xhigh effort as "Extra High".
        string normalized = text.ToLowerInvariant().Replace("extra high", "xhigh", StringComparison.Ordinal);
        return WordPattern().Matches(normalized).Select(match => match.Value).ToHashSet(StringComparer.Ordinal);
    }

    [GeneratedRegex(@"^(?:[-@](?:\d{6,8}|latest))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ReleaseSuffix();

    [GeneratedRegex("[a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex WordPattern();
}
