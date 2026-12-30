using CodeReviewer.Checkout;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// Compares head messages with a build of the base commit by path, severity, code and text. Line numbers shift, so they
/// are ignored. Anything the base build cannot answer stays unknown.
/// </summary>
internal sealed class BuildProvenance
{
    private readonly RepositoryFiles _headFiles;
    private readonly BuildBaseline _baseline;
    private readonly Dictionary<string, string> _oldPaths;
    private readonly HashSet<string> _changedPaths;

    public BuildProvenance(ChangeSet changes, RepositoryFiles headFiles, BuildBaseline baseline)
    {
        _headFiles = headFiles;
        _baseline = baseline;
        _changedPaths = changes.Files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        _oldPaths = changes.Files
            .Where(file => file.Kind == ChangeKind.Renamed)
            .DistinctBy(file => file.NewPath, StringComparer.Ordinal)
            .ToDictionary(file => file.NewPath, file => file.OldPath, StringComparer.Ordinal);
    }

    public IReadOnlyList<(BuildDiagnostic Diagnostic, DiagnosticProvenance Provenance)> Classify(
        IReadOnlyList<BuildDiagnostic> diagnostics)
    {
        List<(BuildDiagnostic Diagnostic, string? BasePath, string Key)> messages = new(diagnostics.Count);
        foreach (BuildDiagnostic diagnostic in diagnostics)
        {
            string? path = diagnostic.Path is null ? null : _oldPaths.GetValueOrDefault(diagnostic.Path, diagnostic.Path);
            messages.Add((diagnostic, path, diagnostic.Fingerprint(path)));
        }

        Dictionary<string, int> headCounts = messages.CountBy(message => message.Key).ToDictionary();
        return messages
            .Select(message => (message.Diagnostic, Classify(
                message.Diagnostic.Path, message.BasePath, message.Key, headCounts[message.Key])))
            .ToList();
    }

    private DiagnosticProvenance Classify(string? path, string? basePath, string key, int headCount)
    {
        if (_baseline.Counts.TryGetValue(key, out int baseCount))
        {
            // With more occurrences than before, nothing shows which of them is the new one.
            return headCount <= baseCount ? DiagnosticProvenance.PreExisting : DiagnosticProvenance.Unknown;
        }

        if (path is not null && basePath is not null && _headFiles.Contains(path) && !_baseline.Files.Contains(basePath))
        {
            // The file is new, so its messages are too, whatever happened to the base build.
            return DiagnosticProvenance.Introduced;
        }

        if (!_baseline.Complete)
        {
            return DiagnosticProvenance.Unknown;
        }

        // A failed base build may not have reached the projects that use the broken one.
        bool certain = _baseline.Outcome == BuildOutcome.Succeeded || (path is not null && _changedPaths.Contains(path));
        return certain ? DiagnosticProvenance.Introduced : DiagnosticProvenance.Unknown;
    }
}
