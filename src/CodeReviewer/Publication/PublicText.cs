using System.Text.RegularExpressions;
using CodeReviewer.Secrets;

namespace CodeReviewer.Publication;

/// <summary>
/// Prepares model output, tool output and GitLab data for publication. It removes secrets and local paths before it
/// shortens and escapes the text, because a model that reads the local checkout can quote absolute paths.
/// </summary>
internal sealed class PublicText
{
    private const string LocalPath = "[local path]";

    private readonly ISecretRedactor _redactor;
    private readonly Regex _checkoutPrefix;
    private readonly Regex _localRoots;

    public PublicText(ISecretRedactor redactor, AppPaths paths)
    {
        _redactor = redactor;
        const RegexOptions options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        _checkoutPrefix = new Regex($@"(?<!\w){ToPattern(paths.WorkspaceRoot)}[\\/][^\s""'`<>|]*?[\\/]source[\\/]+", options);

        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        IEnumerable<string> roots = new[] { paths.WorkspaceRoot, paths.DataDirectory, profile }
            .Where(root => Path.IsPathFullyQualified(root) && Path.GetPathRoot(root) != root)
            .OrderByDescending(root => root.Length)
            .Select(ToPattern)
            .DefaultIfEmpty("(?!)");
        _localRoots = new Regex($@"(?<!\w)(?:{string.Join('|', roots)})(?![\w.-])[^\s""'`<>|)]*", options);
    }

    /// <summary>One escaped line for list items, headings and table cells.</summary>
    public string Inline(string? text, int maxLength = 300) => GitLabMarkdown.EscapeLine(Clean(text), maxLength);

    /// <summary>Escaped text that keeps its line breaks.</summary>
    public string Block(string? text, int maxLength = 4000) => GitLabMarkdown.Escape(Clean(text), maxLength);

    public string Code(string? text, string language = "", int maxLength = 8000) =>
        GitLabMarkdown.CodeBlock(Clean(text), language, maxLength);

    /// <summary>Removes secrets and local paths but escapes nothing. Clean text before cutting it, or a cut token stays unrecognized.</summary>
    public string Clean(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return string.Empty;
        }

        string result = _checkoutPrefix.Replace(_redactor.Redact(text), string.Empty);
        return _localRoots.Replace(result, LocalPath);
    }

    /// <summary>Matches a Windows path with either kind of slash, and the form that Git Bash and WSL use.</summary>
    private static string ToPattern(string path)
    {
        string[] segments = path.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        string first = segments[0].Length == 2 && segments[0][1] == ':'
            ? $"(?:{segments[0][0]}:|/(?:mnt/)?{segments[0][0]}(?=/))"
            : $@"[\\/]*{Regex.Escape(segments[0])}";
        return string.Join(@"[\\/]+", segments.Skip(1).Select(Regex.Escape).Prepend(first));
    }
}
