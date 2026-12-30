using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using CodeReviewer.Checkout;

namespace CodeReviewer.Review;

/// <summary>Checks paths and line numbers from model answers against the pinned change. Safe for parallel use.</summary>
internal sealed class ChangedPathIndex
{
    private readonly string _sourceDirectory;
    private readonly ReviewEvidence _evidence;
    private readonly PathResolver _eligible;
    private readonly PathResolver _changed;
    private readonly Dictionary<string, ChangedFile> _filesByPath = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<int>> _newDiffLines = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<int>> _oldDiffLines = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, int> _lineCounts = new(StringComparer.Ordinal);

    public ChangedPathIndex(ReviewEvidence evidence, string sourceDirectory)
    {
        _evidence = evidence;
        _sourceDirectory = Path.GetFullPath(sourceDirectory);
        AddFiles(evidence.Full);
        AddFiles(evidence.Scope);

        // GitLab positions use the merge base for the old side, so only the complete comparison can supply old lines.
        AddLines(evidence.Full, includeOldLines: true);
        AddLines(evidence.Scope, includeOldLines: false);
        _eligible = new PathResolver(evidence.EligiblePaths, _sourceDirectory);
        _changed = new PathResolver(_filesByPath.Keys, _sourceDirectory);
    }

    /// <summary>Finds a file of the merge request by its new or old path. The complete comparison takes precedence.</summary>
    public bool TryFindChanged(string? text, [NotNullWhen(true)] out ChangedFile? file)
    {
        file = _changed.TryResolve(text, out string? path) ? _filesByPath[path] : null;
        return file is not null;
    }

    /// <summary>Returns the exact eligible path, or null when the file does not have to be covered.</summary>
    public string? FindEligible(string? text)
    {
        if (_eligible.TryResolve(text, out string? path))
        {
            return path;
        }

        return TryFindChanged(text, out ChangedFile? file) && _evidence.EligiblePaths.Contains(file.Path)
            ? file.Path
            : null;
    }

    public bool IsCopied(string path) =>
        _filesByPath.TryGetValue(path, out ChangedFile? file) && file.Kind == ChangeKind.Copied;

    /// <summary>True when the line exists in the pinned head file or is part of the diff.</summary>
    public bool HasNewLine(ChangedFile file, int line) =>
        Contains(_newDiffLines, file.Path, line) || line <= _lineCounts.GetOrAdd(file.NewPath, CountLines);

    /// <summary>True when the complete merge request diff shows this line of the merge base file.</summary>
    public bool HasOldLine(ChangedFile file, int line) => Contains(_oldDiffLines, file.Path, line);

    private void AddFiles(ChangeSet changes)
    {
        foreach (ChangedFile file in changes.Files)
        {
            _filesByPath.TryAdd(file.Path, file);
        }

        // A path that also exists as a new path was added above and wins over the old name of a renamed file.
        foreach (ChangedFile file in changes.Files.Where(file => file.Kind == ChangeKind.Renamed))
        {
            _filesByPath.TryAdd(file.OldPath, file);
        }
    }

    private void AddLines(ChangeSet changes, bool includeOldLines)
    {
        foreach ((string path, IReadOnlyList<DiffLine> lines) in changes.HunkLines)
        {
            GetOrAdd(_newDiffLines, path).UnionWith(lines.Select(line => line.NewLine).OfType<int>());
            if (includeOldLines)
            {
                GetOrAdd(_oldDiffLines, path).UnionWith(lines.Select(line => line.OldLine).OfType<int>());
            }
        }
    }

    private static HashSet<int> GetOrAdd(Dictionary<string, HashSet<int>> index, string path)
    {
        if (!index.TryGetValue(path, out HashSet<int>? lines))
        {
            lines = [];
            index[path] = lines;
        }

        return lines;
    }

    private static bool Contains(Dictionary<string, HashSet<int>> index, string path, int line) =>
        index.TryGetValue(path, out HashSet<int>? lines) && lines.Contains(line);

    private int CountLines(string path)
    {
        try
        {
            FileInfo file = new(Path.GetFullPath(Path.Combine(_sourceDirectory, path)));
            bool inside = file.FullName.StartsWith(
                _sourceDirectory + Path.DirectorySeparatorChar,
                StringComparison.OrdinalIgnoreCase);
            if (!inside || !file.Exists || file.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                return 0;
            }

            return File.ReadLines(file.FullName).Count();
        }
        catch (Exception exception) when (exception
            is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            // The diff lines still allow a valid position when the file itself cannot be read.
            return 0;
        }
    }
}
