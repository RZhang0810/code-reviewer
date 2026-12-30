namespace CodeReviewer.Diagnostics;

/// <summary>Helpers for repository-relative paths, which always use forward slashes.</summary>
internal static class RepositoryPath
{
    /// <summary>Returns the containing directory, or an empty string for the repository root.</summary>
    public static string DirectoryOf(string path)
    {
        int separator = path.LastIndexOf('/');
        return separator < 0 ? string.Empty : path[..separator];
    }

    /// <summary>Resolves a path against a repository directory. Returns null when it leaves the repository.</summary>
    public static string? Combine(string directory, string path)
    {
        List<string> segments = [];
        foreach (string segment in $"{directory}/{path}".Split('/'))
        {
            if (segment.Length == 0 || segment == ".")
            {
                continue;
            }

            if (segment != "..")
            {
                segments.Add(segment);
            }
            else if (segments.Count == 0)
            {
                return null;
            }
            else
            {
                segments.RemoveAt(segments.Count - 1);
            }
        }

        return string.Join('/', segments);
    }
}
