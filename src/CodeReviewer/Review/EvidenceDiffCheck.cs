using CodeReviewer.Checkout;
using CodeReviewer.GitLab.Contracts;

namespace CodeReviewer.Review;

/// <summary>The result of comparing GitLab's own diff list with Git's comparison of the pinned commits.</summary>
/// <param name="Notes">Content that GitLab left out and Git supplied.</param>
/// <param name="Gaps">Files whose content is really missing.</param>
/// <param name="Recovered">By file path, why GitLab did not show the content.</param>
internal sealed record EvidenceDiffCheck(
    IReadOnlyList<string> Notes,
    IReadOnlyList<string> Gaps,
    IReadOnlyDictionary<string, string> Recovered)
{
    private const int MaxNamedFiles = 20;

    /// <summary>Used when GitLab could not list the diff.</summary>
    public static EvidenceDiffCheck Unavailable { get; } = new(
        ["GitLab could not list the diff of this merge request, so the file list was not cross-checked. All content comes from Git at the pinned commits."],
        [],
        new Dictionary<string, string>());

    public static EvidenceDiffCheck Compare(IReadOnlyList<GitLabDiffFile> gitLab, ChangeSet git)
    {
        // Git and GitLab may disagree on whether a change is a rename, so both paths of a file count as listed.
        HashSet<string> knownToGit = git.Files
            .SelectMany(file => new[] { file.NewPath, file.OldPath })
            .ToHashSet(StringComparer.Ordinal);
        Dictionary<string, GitLabDiffFile> listed = new(StringComparer.Ordinal);
        foreach (GitLabDiffFile file in gitLab)
        {
            listed.TryAdd(file.OldPath, file);
            listed[file.NewPath] = file;
        }

        List<string> gaps = gitLab
            .Select(file => file.DeletedFile ? file.OldPath : file.NewPath)
            .Where(path => !knownToGit.Contains(path))
            .Select(path => $"GitLab lists \"{path}\" as changed, but Git finds no change to it between the pinned commits.")
            .ToList();
        Dictionary<string, string> recovered = new(StringComparer.Ordinal);
        foreach (ChangedFile file in git.EligibleFiles)
        {
            if (FindOmission(file, listed.GetValueOrDefault(file.Path)) is string reason)
            {
                recovered[file.Path] = reason;
            }
        }

        return new EvidenceDiffCheck(DescribeRecovered(recovered), gaps, recovered);
    }

    private static string? FindOmission(ChangedFile file, GitLabDiffFile? listed)
    {
        if (listed is null)
        {
            return "not listed";
        }

        if (listed.TooLarge)
        {
            return "too large";
        }

        if (listed.Collapsed)
        {
            return "collapsed";
        }

        return !file.Binary && file.AddedLines + file.RemovedLines > 0 && string.IsNullOrEmpty(listed.Diff)
            ? "no content"
            : null;
    }

    private static List<string> DescribeRecovered(Dictionary<string, string> recovered) => recovered
        .GroupBy(entry => entry.Value, entry => entry.Key)
        .Select(group =>
        {
            List<string> paths = group.ToList();
            string names = string.Join(", ", paths.Take(MaxNamedFiles));
            string more = paths.Count > MaxNamedFiles ? $" and {paths.Count - MaxNamedFiles} more" : string.Empty;
            return $"GitLab's diff omits content ({group.Key}) that was read from Git at the pinned commits: {names}{more}.";
        })
        .ToList();
}
