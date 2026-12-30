using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// Collects MSBuild errors and warnings from the container output, line by line, and maps container paths back to the
/// repository. The output is untrusted, so line length and message count are bounded.
/// </summary>
internal sealed class BuildOutputParser
{
    private const int MaxPerSeverity = 1000;
    private const int MaxLineLength = 8192;
    private const string SourcePrefix = BuildContainer.SourceCopy + "/";
    internal const string UnspecifiedCode = "MSBUILD";

    // MSBuild's canonical format: origin(line,column): subcategory severity code: message [project]
    private static readonly Regex DiagnosticLine = new(
        @"^\s*(?:\d+(?::\d+)?>)?
        (?<origin>.*?)(?:\((?<line>\d+)[\d,\-]*\))?\s*:\s+
        (?:[^:]*\s)?(?<severity>error|warning)(?:\s+(?<code>[A-Za-z][\w.\-]*))?\s*:\s*
        (?<message>.*)$",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.IgnorePatternWhitespace);

    private readonly HashSet<BuildDiagnostic> _seen = [];
    private readonly List<BuildDiagnostic> _diagnostics = [];
    private readonly Stopwatch _timer = Stopwatch.StartNew();
    private int _errorCount;
    private int _warningCount;

    public IReadOnlyList<BuildDiagnostic> Diagnostics => _diagnostics;

    // Output after MSBuild starts is untrusted. These markers are for timing only.
    public long? StartedMs { get; private set; }
    public long? SourceReadyMs { get; private set; }
    public long? BuildingMs { get; private set; }
    public long? FinishedMs { get; private set; }
    public long? ShutdownMs => _timer.ElapsedMilliseconds - FinishedMs;

    /// <summary>True when messages were dropped or cut short by a limit.</summary>
    public bool Truncated { get; private set; }

    /// <summary>True when the container ran out of temporary space, which makes other messages unreliable.</summary>
    public bool OutOfSpace { get; private set; }

    public void ReadLine(string line)
    {
        switch (line)
        {
            case "code-reviewer:started":
                StartedMs ??= _timer.ElapsedMilliseconds;
                return;
            case "code-reviewer:source-ready":
                SourceReadyMs ??= _timer.ElapsedMilliseconds;
                return;
            case "code-reviewer:building":
                BuildingMs ??= _timer.ElapsedMilliseconds;
                return;
            case "code-reviewer:finished":
                FinishedMs = _timer.ElapsedMilliseconds;
                return;
        }

        if (line.Contains("No space left on device", StringComparison.Ordinal))
        {
            OutOfSpace = true;
        }

        if (!line.Contains("error", StringComparison.Ordinal) && !line.Contains("warning", StringComparison.Ordinal))
        {
            return;
        }

        if (line.Length > MaxLineLength)
        {
            Truncated = true;
            line = line[..MaxLineLength];
        }

        Match match = DiagnosticLine.Match(line);
        if (match.Success)
        {
            Add(CreateDiagnostic(match));
        }
    }

    private void Add(BuildDiagnostic diagnostic)
    {
        // A project that targets several frameworks repeats the same message for each of them.
        if (!_seen.Add(diagnostic))
        {
            return;
        }

        int count = diagnostic.IsError ? ++_errorCount : ++_warningCount;
        if (count > MaxPerSeverity)
        {
            _seen.Remove(diagnostic);
            Truncated = true;
            return;
        }

        _diagnostics.Add(diagnostic);
    }

    private static BuildDiagnostic CreateDiagnostic(Match match)
    {
        (string message, string? project) = SplitProject(match.Groups["message"].Value.Trim());
        string origin = match.Groups["origin"].Value.Trim().Replace('\\', '/');
        string? path = ResolvePath(origin, project);
        int? line = path is not null
            && int.TryParse(match.Groups["line"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                ? number
                : null;
        Group code = match.Groups["code"];
        return new BuildDiagnostic(
            path ?? project,
            line,
            match.Groups["severity"].Value == "error",
            code.Success ? code.Value : UnspecifiedCode,
            RemoveContainerPaths(message));
    }

    /// <summary>Splits off the trailing project path, which may carry properties after two colons.</summary>
    private static (string Message, string? Project) SplitProject(string message)
    {
        int start = message.EndsWith(']') ? message.LastIndexOf(" [/", StringComparison.Ordinal) : -1;
        if (start < 0)
        {
            return (message, null);
        }

        string project = message[(start + 2)..^1];
        int properties = project.IndexOf("::", StringComparison.Ordinal);
        string path = properties < 0 ? project : project[..properties];
        return (message[..start].TrimEnd(), ToRepositoryPath(path));
    }

    /// <summary>Returns null for a tool name such as CSC and for files outside the source, such as SDK targets.</summary>
    private static string? ResolvePath(string origin, string? project)
    {
        if (origin.StartsWith('/'))
        {
            return ToRepositoryPath(origin);
        }

        return origin.Contains('.') && project is not null
            ? RepositoryPath.Combine(RepositoryPath.DirectoryOf(project), origin)
            : null;
    }

    private static string? ToRepositoryPath(string path) =>
        path.StartsWith(SourcePrefix, StringComparison.Ordinal)
            ? RepositoryPath.Combine(string.Empty, path[SourcePrefix.Length..])
            : null;

    private static string RemoveContainerPaths(string message) =>
        message
            .Replace(SourcePrefix, string.Empty, StringComparison.Ordinal)
            .Replace(BuildContainer.PackageCacheMount + "/", "packages/", StringComparison.Ordinal);
}
