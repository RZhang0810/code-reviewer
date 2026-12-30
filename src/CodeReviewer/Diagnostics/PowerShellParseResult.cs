namespace CodeReviewer.Diagnostics;

/// <summary>Syntax errors of one commit's files, together with the files that could not be checked.</summary>
/// <param name="ParsedIds">Files that were parsed.</param>
/// <param name="Skipped">Files that were not parsed, with a short reason that is safe to publish.</param>
internal sealed record PowerShellParseResult(
    IReadOnlySet<int> ParsedIds,
    IReadOnlyList<PowerShellSyntaxError> Errors,
    IReadOnlyList<(PowerShellFile File, string Problem)> Skipped)
{
    public static PowerShellParseResult Empty { get; } = new(new HashSet<int>(), [], []);

    /// <summary>False when the file was not parsed or has so many errors that some were dropped.</summary>
    public bool IsComplete(int id) =>
        ParsedIds.Contains(id) && Errors.Count(error => error.Id == id) < PowerShellParser.MaxErrorsPerFile;
}
