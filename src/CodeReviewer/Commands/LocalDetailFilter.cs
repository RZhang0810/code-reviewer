using System.Text.RegularExpressions;
using CodeReviewer.Persistence;
using CodeReviewer.Secrets;

namespace CodeReviewer.Commands;

/// <summary>
/// Removes details of this computer from model text before it is published: credentials, native session IDs and local
/// paths. The prompt forbids them too, but a prompt is not a safeguard.
/// </summary>
internal sealed class LocalDetailFilter(AppPaths paths, ISecretRedactor redactor, ISessionStore sessions)
{
    private const string Removed = "[removed]";
    private const string LocalPath = "[local path]";

    private readonly Lazy<Regex> _checkout = new(() => CreateCheckoutPattern(paths.WorkspaceRoot));
    private readonly Lazy<Regex?> _localRoots = new(() => CreateRootPattern(paths));

    public async Task<string> CleanAsync(MergeRequestKey mergeRequest, string text, CancellationToken cancellationToken)
    {
        string result = redactor.Redact(text);
        foreach (AgentSession session in await sessions.ListAsync(mergeRequest, cancellationToken))
        {
            if (session.NativeSessionId.Length > 0)
            {
                result = result.Replace(session.NativeSessionId, Removed, StringComparison.OrdinalIgnoreCase);
            }
        }

        // A path inside the checkout becomes the repository path, which is what the reader needs.
        result = _checkout.Value.Replace(result, string.Empty);
        return _localRoots.Value?.Replace(result, LocalPath) ?? result;
    }

    private static Regex CreateCheckoutPattern(string workspaceRoot) =>
        Create(EscapeRoot(workspaceRoot) + @"[\\/]+(?:[^\\/\r\n]+[\\/]+){0,6}?source(?:[\\/]+|(?![\w.-]))");

    private static Regex? CreateRootPattern(AppPaths paths)
    {
        string[] roots =
        [
            paths.WorkspaceRoot,
            paths.DataDirectory,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
        ];
        List<string> patterns = roots.Where(root => root.Length > 3).Select(EscapeRoot).ToList();
        return patterns.Count == 0
            ? null
            : Create($@"(?:{string.Join('|', patterns)})[^\s""'`<>|*?()\[\]]*");
    }

    /// <summary>Matches the root with either kind of slash, doubled backslashes and the <c>/c/</c> form of Git Bash.</summary>
    private static string EscapeRoot(string root)
    {
        string full = Path.TrimEndingDirectorySeparator(root);
        string[] parts = full.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        string rest = string.Concat(parts.Skip(1).Select(part => @"[\\/]+" + Regex.Escape(part)));
        bool hasDrive = parts[0].Length == 2 && parts[0][1] == ':';
        return hasDrive
            ? $@"(?:{parts[0]}|/{parts[0][0]}){rest}"
            : @"[\\/]*" + Regex.Escape(parts[0]) + rest;
    }

    private static Regex Create(string pattern) =>
        new(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
}
