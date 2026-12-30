using System.Diagnostics.CodeAnalysis;

namespace CodeReviewer.Review;

/// <summary>Finds the repository path a model meant, despite another slash direction, letter case or a common prefix.</summary>
internal sealed class PathResolver
{
    private static readonly string[] OptionalPrefixes = ["source/", "a/", "b/"];

    private readonly string _sourcePrefix;
    private readonly HashSet<string> _paths = new(StringComparer.Ordinal);

    /// <summary>A null value marks paths that differ only in letter case, which must not be guessed.</summary>
    private readonly Dictionary<string, string?> _pathsIgnoringCase = new(StringComparer.OrdinalIgnoreCase);

    public PathResolver(IEnumerable<string> paths, string sourceDirectory)
    {
        _sourcePrefix = sourceDirectory.Replace('\\', '/').TrimEnd('/') + "/";
        foreach (string path in paths)
        {
            if (_paths.Add(path) && !_pathsIgnoringCase.TryAdd(path, path))
            {
                _pathsIgnoringCase[path] = null;
            }
        }
    }

    public bool TryResolve(string? text, [NotNullWhen(true)] out string? path)
    {
        List<string> variants = CreateVariants(text);
        path = variants.Find(_paths.Contains)
            ?? variants
                .Select(variant => _pathsIgnoringCase.GetValueOrDefault(variant))
                .FirstOrDefault(match => match is not null);
        return path is not null;
    }

    private List<string> CreateVariants(string? text)
    {
        string path = (text ?? string.Empty).Trim().Replace('\\', '/');
        if (path.StartsWith(_sourcePrefix, StringComparison.OrdinalIgnoreCase))
        {
            path = path[_sourcePrefix.Length..];
        }

        while (path.StartsWith("./", StringComparison.Ordinal))
        {
            path = path[2..];
        }

        List<string> variants = [path];
        variants.AddRange(OptionalPrefixes
            .Where(prefix => path.StartsWith(prefix, StringComparison.Ordinal))
            .Select(prefix => path[prefix.Length..]));
        return variants;
    }
}
