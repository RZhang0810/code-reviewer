using System.Globalization;

namespace CodeReviewer.Dashboard;

/// <summary>Replaces internal project keys in log texts with the aliases that a person knows.</summary>
internal sealed class LogNames(ReviewerSettings settings)
{
    private readonly (string Key, string Alias)[] _names =
    [
        .. settings.Projects
            .Where(project => !string.IsNullOrWhiteSpace(project.Alias))
            .Select(project => (new ProjectKey(project.Instance, project.ProjectId).ToString(), project.Alias))

            // A longer alias can begin with a shorter one.
            .OrderByDescending(name => name.Alias.Length)
    ];

    /// <summary>For example "main/108!3" becomes "billing-api !3".</summary>
    public string Rewrite(string text)
    {
        if (!text.Contains('!'))
        {
            return text;
        }

        foreach ((string key, string alias) in _names)
        {
            text = text.Replace($"{key}!", $"{alias} !", StringComparison.Ordinal);
        }

        return text;
    }

    /// <summary>Splits "billing-api !3: text" into its parts. A text that names no project first stays whole.</summary>
    public (string? Project, long? Iid, string Text) Split(string text)
    {
        foreach ((_, string alias) in _names)
        {
            if (!text.StartsWith(alias, StringComparison.Ordinal))
            {
                continue;
            }

            string rest = text[alias.Length..];
            if (rest.StartsWith(": ", StringComparison.Ordinal))
            {
                return (alias, null, Capitalize(rest[2..]));
            }

            int colon = rest.IndexOf(": ", StringComparison.Ordinal);
            if (rest.StartsWith(" !", StringComparison.Ordinal)
                && colon > 2
                && long.TryParse(rest[2..colon], NumberStyles.None, CultureInfo.InvariantCulture, out long iid))
            {
                return (alias, iid, Capitalize(rest[(colon + 2)..]));
            }
        }

        return (null, null, text);
    }

    private static string Capitalize(string text) =>
        text.Length == 0 ? text : char.ToUpperInvariant(text[0]) + text[1..];
}
