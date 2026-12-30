namespace CodeReviewer.Diagnostics;

/// <summary>The files of one commit, for lookups that must tell a missing file from a wrong letter case.</summary>
internal sealed class RepositoryFiles(IReadOnlyList<string> files)
{
    private readonly HashSet<string> _exact = files.ToHashSet(StringComparer.Ordinal);
    private readonly HashSet<string> _ignoringCase = files.ToHashSet(StringComparer.OrdinalIgnoreCase);

    public bool Contains(string path) => _exact.Contains(path);

    public bool DiffersOnlyInCase(string? path) =>
        path is not null && !_exact.Contains(path) && _ignoringCase.Contains(path);
}
