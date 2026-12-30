using System.Diagnostics.CodeAnalysis;

namespace CodeReviewer.Configuration;

/// <summary>Parses the configured GitLab address and keeps its port and installation subpath.</summary>
internal static class GitLabBaseUrl
{
    private const string Rule =
        "Use an absolute https address such as https://gitlab.example.com/ with an optional port and subpath, "
        + "and without a user name, query or fragment.";

    /// <summary>Returns the address with a trailing slash, so relative API paths are appended to any subpath.</summary>
    public static bool TryParse(
        string? value,
        [NotNullWhen(true)] out Uri? baseUrl,
        [NotNullWhen(false)] out string? problem)
    {
        baseUrl = null;
        problem = FindProblem(value, out Uri? parsed);
        if (problem is not null || parsed is null)
        {
            problem ??= Rule;
            return false;
        }

        baseUrl = new Uri(parsed.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        return true;
    }

    private static string? FindProblem(string? value, out Uri? parsed)
    {
        parsed = null;

        // An empty user name, query or fragment disappears in Uri, so the raw text is checked for the separators.
        if (string.IsNullOrWhiteSpace(value) || value.AsSpan().ContainsAny(@"@?#%\ ") || value.Any(char.IsControl))
        {
            return Rule;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out parsed)
            || parsed.Scheme != Uri.UriSchemeHttps
            || parsed.Host.Length == 0
            || parsed.AbsolutePath.Contains("//", StringComparison.Ordinal))
        {
            return Rule;
        }

        return parsed.AbsolutePath.Contains("/api/", StringComparison.OrdinalIgnoreCase)
            || parsed.AbsolutePath.EndsWith("/api", StringComparison.OrdinalIgnoreCase)
            ? "Leave out the API path. Only the GitLab origin and its installation subpath belong here."
            : null;
    }
}
