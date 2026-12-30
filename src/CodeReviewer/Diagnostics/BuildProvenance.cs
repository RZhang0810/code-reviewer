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
    private readonly Dictionary<MessageKey, int> _baseCounts;

    public BuildProvenance(ChangeSet changes, RepositoryFiles headFiles, BuildBaseline baseline)
    {
        _headFiles = headFiles;
        _baseline = baseline;
        _changedPaths = changes.Files.Select(file => file.Path).ToHashSet(StringComparer.Ordinal);
        _oldPaths = changes.Files
            .Where(file => file.Kind == ChangeKind.Renamed)
            .DistinctBy(file => file.NewPath, StringComparer.Ordinal)
            .ToDictionary(file => file.NewPath, file => file.OldPath, StringComparer.Ordinal);
        _baseCounts = baseline.Result.Diagnostics
            .CountBy(diagnostic => new MessageKey(diagnostic, diagnostic.Path))
            .ToDictionary();
    }

    public IReadOnlyList<(BuildDiagnostic Diagnostic, DiagnosticProvenance Provenance)> Classify(
        IReadOnlyList<BuildDiagnostic> diagnostics)
    {
        Dictionary<MessageKey, int> headCounts = diagnostics.CountBy(CreateKey).ToDictionary();
        return diagnostics
            .Select(diagnostic => (diagnostic, Classify(diagnostic, headCounts)))
            .ToList();
    }

    private DiagnosticProvenance Classify(BuildDiagnostic diagnostic, Dictionary<MessageKey, int> headCounts)
    {
        MessageKey key = CreateKey(diagnostic);
        if (_baseCounts.TryGetValue(key, out int baseCount))
        {
            // With more occurrences than before, nothing shows which of them is the new one.
            return headCounts[key] <= baseCount ? DiagnosticProvenance.PreExisting : DiagnosticProvenance.Unknown;
        }

        if (diagnostic.Path is not null
            && key.Path is not null
            && _headFiles.Contains(diagnostic.Path)
            && !_baseline.Files.Contains(key.Path))
        {
            // The file is new, so its messages are too, whatever happened to the base build.
            return DiagnosticProvenance.Introduced;
        }

        if (!_baseline.Result.Complete)
        {
            return DiagnosticProvenance.Unknown;
        }

        // A failed base build may not have reached the projects that use the broken one.
        bool certain = _baseline.Result.Outcome == BuildOutcome.Succeeded
            || (diagnostic.Path is not null && _changedPaths.Contains(diagnostic.Path));
        return certain ? DiagnosticProvenance.Introduced : DiagnosticProvenance.Unknown;
    }

    private MessageKey CreateKey(BuildDiagnostic diagnostic) =>
        new(diagnostic, diagnostic.Path is null ? null : _oldPaths.GetValueOrDefault(diagnostic.Path, diagnostic.Path));

    private readonly record struct MessageKey(string? Path, bool IsError, string Code, string Message)
    {
        public MessageKey(BuildDiagnostic diagnostic, string? path)
            : this(path, diagnostic.IsError, diagnostic.Code, diagnostic.Message)
        {
        }
    }
}
