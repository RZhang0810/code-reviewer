namespace CodeReviewer.Publication;

/// <summary>
/// Builds links to one merge request from the configured address. Every value is percent-encoded, so a link cannot
/// break out of Markdown. A link is null while the project path is unknown.
/// </summary>
internal sealed class GitLabLinks(ProjectContext project, long iid)
{
    private readonly string? _projectUrl = string.IsNullOrWhiteSpace(project.Runtime.PathWithNamespace)
        ? null
        : project.BaseUrl.AbsoluteUri.TrimEnd('/') + "/" + EscapePath(project.Runtime.PathWithNamespace);

    public string? Commit(string sha) => Build($"commit/{Uri.EscapeDataString(sha)}");

    public string? Note(long noteId) => Build($"merge_requests/{iid}#note_{noteId}");

    public string? Pipeline(long pipelineId) => Build($"pipelines/{pipelineId}");

    /// <summary>Links to a file, a line or a range of lines at an exact commit.</summary>
    public string? File(string sha, string path, int? startLine, int? endLine)
    {
        string anchor = (startLine, endLine) switch
        {
            (null, _) => string.Empty,
            (int start, int end) when end > start => $"#L{start}-{end}",
            (int start, _) => $"#L{start}"
        };
        return Build($"blob/{Uri.EscapeDataString(sha)}/{EscapePath(path)}{anchor}");
    }

    /// <summary>Links to the code of a location at a revision, on the side of the diff that it points to.</summary>
    public string? Location(CodeLocation location, RevisionIdentity revision)
    {
        string sha = location.Side == DiffSide.New ? revision.HeadSha : revision.BaseSha;
        return File(sha, location.Path, location.StartLine, location.EndLine);
    }

    /// <summary>Returns a URL that GitLab reported only when it belongs to the configured instance.</summary>
    public string? Trusted(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out Uri? parsed)
        && project.BaseUrl.IsBaseOf(parsed)
        && parsed.AbsoluteUri.IndexOfAny(['(', ')', '<', '>', '[', ']', '|', '"', '\'', '\\', '*', '`']) < 0
            ? parsed.AbsoluteUri
            : null;

    /// <summary>Formats a Markdown link around text that is already escaped.</summary>
    public static string Format(string escapedText, string? url) =>
        url is null ? escapedText : $"[{escapedText}]({url})";

    /// <summary>Formats a short commit ID that links to the commit.</summary>
    public string FormatCommit(string sha) =>
        Format(GitLabMarkdown.InlineCode(sha.Length > 8 ? sha[..8] : sha), Commit(sha));

    private string? Build(string relative) => _projectUrl is null ? null : $"{_projectUrl}/-/{relative}";

    private static string EscapePath(string path) =>
        string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
}
