namespace CodeReviewer.Checkout;

/// <summary>
/// Recognizes machine-written files by name. Only bundles and source maps are left out of a review: nobody edits them
/// and their very long lines cannot be commented on usefully. Lock files and generated source stay eligible because a
/// change there can alter dependencies or behavior. An attribute in the repository only labels a file, since the
/// author of a merge request could otherwise use it to hide code from the review.
/// </summary>
internal static class GeneratedFileRules
{
    public const string BundleReason = "Generated bundle or source map, recognized by its file name.";

    private static readonly string[] BundleSuffixes = [".min.js", ".min.css", ".js.map", ".css.map"];

    private static readonly string[] GeneratedSuffixes =
    [
        ".designer.cs",
        ".designer.vb",
        ".g.cs",
        ".g.i.cs",
        ".generated.cs",
        "modelsnapshot.cs"
    ];

    private static readonly HashSet<string> LockFiles = new(StringComparer.OrdinalIgnoreCase)
    {
        "cargo.lock",
        "composer.lock",
        "gemfile.lock",
        "go.sum",
        "npm-shrinkwrap.json",
        "package-lock.json",
        "packages.lock.json",
        "pnpm-lock.yaml",
        "poetry.lock",
        "yarn.lock"
    };

    public static bool IsBundle(string path) => HasSuffix(path, BundleSuffixes);

    public static bool IsGenerated(string path) =>
        IsBundle(path) || HasSuffix(path, GeneratedSuffixes) || LockFiles.Contains(path[(path.LastIndexOf('/') + 1)..]);

    private static bool HasSuffix(string path, string[] suffixes) =>
        suffixes.Any(suffix => path.EndsWith(suffix, StringComparison.OrdinalIgnoreCase));
}
