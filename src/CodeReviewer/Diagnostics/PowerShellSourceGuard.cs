using System.Text.RegularExpressions;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// Finds files that PowerShell cannot parse without looking up modules. For <c>using module</c> the parser runs
/// Get-Module on the named path, which can even be a network share, and for DSC it imports resource modules. The checks
/// look at the whole text, so a mention in a comment also counts.
/// </summary>
internal static class PowerShellSourceGuard
{
    private const long MaxFileBytes = 5 * 1024 * 1024;

    // PowerShell allows line continuations and block comments between the words. Keywords ignore case, so the patterns
    // are applied to upper-case text.
    private static readonly Regex UsingCode = new(
        @"USING(?:[\s`]|<#.*?#>)+(?:MODULE|ASSEMBLY)",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static readonly Regex Configuration = new(
        """(?:^|[\r\n;{}()\]=&|]|#>)[\s`]*CONFIGURATION[\s`]+(?:[^\s{}"']+|"[^"\r\n]*"|'[^'\r\n]*')[\s`]*\{""",
        RegexOptions.NonBacktracking | RegexOptions.CultureInvariant);

    /// <summary>Returns the full path of an exported file, or null with a reason when it must not be parsed.</summary>
    public static async Task<(string? FullPath, string? Problem)> CheckAsync(
        string root,
        string repositoryPath,
        CancellationToken cancellationToken)
    {
        string? fullPath = ResolveRegularFile(root, repositoryPath);
        if (fullPath is null)
        {
            return (null, "not a regular file");
        }

        if (new FileInfo(fullPath).Length > MaxFileBytes)
        {
            return (null, "too large");
        }

        string text = (await File.ReadAllTextAsync(fullPath, cancellationToken)).ToUpperInvariant();
        if (UsingCode.IsMatch(text))
        {
            return (null, "mentions 'using module' or 'using assembly'");
        }

        return text.Contains("IMPORT-DSCRESOURCE", StringComparison.Ordinal) || Configuration.IsMatch(text)
            ? (null, "declares a DSC configuration")
            : (fullPath, null);
    }

    /// <summary>Rejects paths outside the export and symbolic links, which could point at any file of this computer.</summary>
    private static string? ResolveRegularFile(string root, string repositoryPath)
    {
        string fullRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string fullPath = Path.GetFullPath(Path.Combine(fullRoot, repositoryPath));
        if (!fullPath.StartsWith(fullRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(fullPath))
        {
            return null;
        }

        for (string? current = fullPath;
            current is not null && current.Length > fullRoot.Length;
            current = Path.GetDirectoryName(current))
        {
            if (File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
            {
                return null;
            }
        }

        return fullPath;
    }
}
