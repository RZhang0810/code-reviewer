using System.Text.RegularExpressions;

namespace CodeReviewer.Configuration;

/// <summary>
/// The strict pattern for instance keys, agent keys, aliases and secret references. These names become file names and
/// console arguments, so separators, leading or trailing dots and Windows device names are not allowed.
/// </summary>
internal static partial class SafeName
{
    public const string Rule =
        "Use 1 to 100 letters, digits, dots, hyphens or underscores, starting and ending with a letter or digit.";

    public static bool IsValid(string? name) => name is not null && Pattern().IsMatch(name);

    [GeneratedRegex(
        @"\A(?!(?:con|prn|aux|nul|com[0-9]|lpt[0-9])(?:\.|\z))[a-z0-9](?:[a-z0-9._-]{0,98}[a-z0-9])?\z",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Pattern();
}
