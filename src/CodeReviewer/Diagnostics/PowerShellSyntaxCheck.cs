using CodeReviewer.Checkout;
using CodeReviewer.Secrets;

namespace CodeReviewer.Diagnostics;

/// <summary>
/// Reports syntax errors in changed PowerShell files. The files are parsed as text and never run. The base versions
/// are parsed as well, but only for files with errors.
/// </summary>
internal sealed class PowerShellSyntaxCheck(
    PowerShellParser parser,
    ISecretRedactor redactor,
    ILogger<PowerShellSyntaxCheck> logger)
{
    public const string Name = "PowerShell syntax";

    private const int MaxFiles = 500;
    private const int MaxListedFiles = 5;
    private const int MaxFileNameLength = 120;

    private static readonly HashSet<string> Extensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".ps1", ".psm1", ".psd1"
    };

    public async Task<DiagnosticCheck> RunAsync(
        ChangeSet changes,
        string baseSha,
        DiagnosticsWorkspace workspace,
        CancellationToken cancellationToken)
    {
        List<ChangedFile> changed = changes.Files
            .Where(file => file.Kind != ChangeKind.Deleted && Extensions.Contains(Path.GetExtension(file.NewPath)))
            .ToList();
        if (changed.Count == 0)
        {
            return CreateCheck(DiagnosticState.NotApplicable, "No PowerShell file changed.");
        }

        List<PowerShellFile> files = changed
            .Take(MaxFiles)
            .Select((file, index) => new PowerShellFile(index, file.NewPath))
            .ToList();
        PowerShellParseResult head = await parser.ParseAsync(files, workspace.HeadSha, workspace, cancellationToken);
        string omitted = DescribeOmitted(head.Skipped, changed.Count - files.Count);
        if (head.ParsedIds.Count == 0)
        {
            return CreateCheck(DiagnosticState.Skipped, $"No changed PowerShell file could be parsed. {omitted}");
        }

        string parsed = $"Parsed {DiagnosticMessageList.Count(head.ParsedIds.Count, "changed PowerShell file")}";
        if (head.Errors.Count == 0)
        {
            return CreateCheck(DiagnosticState.Passed, $"{parsed} without syntax errors. {omitted}");
        }

        PowerShellParseResult? baseline =
            await TryParseBaseAsync(changed, head.Errors, baseSha, workspace, cancellationToken);
        List<DiagnosticMessage> messages = Classify(changed, head.Errors, baseline);
        string summary = $"{parsed}: {DiagnosticMessageList.Count(head.Errors.Count, "syntax error")}. "
            + $"{DescribeProvenance(messages)} {omitted}";
        return CreateCheck(DiagnosticState.Failed, summary, DiagnosticMessageList.Create(messages, redactor));
    }

    /// <summary>Returns null when the base versions could not be parsed. That leaves the provenance unknown.</summary>
    private async Task<PowerShellParseResult?> TryParseBaseAsync(
        List<ChangedFile> changed,
        IReadOnlyList<PowerShellSyntaxError> errors,
        string baseSha,
        DiagnosticsWorkspace workspace,
        CancellationToken cancellationToken)
    {
        List<PowerShellFile> files = errors
            .Select(error => error.Id)
            .Distinct()
            .Where(id => ExistedBefore(changed[id]))
            .Select(id => new PowerShellFile(id, changed[id].OldPath))
            .ToList();
        if (files.Count == 0)
        {
            return PowerShellParseResult.Empty;
        }

        try
        {
            return await parser.ParseAsync(files, baseSha, workspace, cancellationToken);
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(
                "The base PowerShell files of {MergeRequest} could not be parsed: {ErrorType}: {Error}",
                workspace.MergeRequest,
                exception.GetType().Name,
                redactor.Summarize(exception.Message));
            return null;
        }
    }

    private static List<DiagnosticMessage> Classify(
        List<ChangedFile> changed,
        IReadOnlyList<PowerShellSyntaxError> errors,
        PowerShellParseResult? baseline)
    {
        Dictionary<(int, string, string), int> headCounts = errors.CountBy(CreateKey).ToDictionary();
        Dictionary<(int, string, string), int> baseCounts =
            (baseline?.Errors ?? []).CountBy(CreateKey).ToDictionary();
        return errors
            .Select(error => new DiagnosticMessage(
                changed[error.Id].NewPath,
                error.Line,
                DiagnosticMessageList.Error,
                error.ErrorId,
                error.Message,
                ClassifyError(error)))
            .ToList();

        DiagnosticProvenance ClassifyError(PowerShellSyntaxError error)
        {
            if (!ExistedBefore(changed[error.Id]))
            {
                return DiagnosticProvenance.Introduced;
            }

            if (!baseCounts.TryGetValue(CreateKey(error), out int baseCount))
            {
                return baseline is not null && baseline.IsComplete(error.Id)
                    ? DiagnosticProvenance.Introduced
                    : DiagnosticProvenance.Unknown;
            }

            // With more occurrences than before, nothing shows which of them is the new one.
            return headCounts[CreateKey(error)] <= baseCount
                ? DiagnosticProvenance.PreExisting
                : DiagnosticProvenance.Unknown;
        }
    }

    private static (int, string, string) CreateKey(PowerShellSyntaxError error) =>
        (error.Id, error.ErrorId, error.Message);

    private static bool ExistedBefore(ChangedFile file) => file.Kind is not (ChangeKind.Added or ChangeKind.Copied);

    private static string DescribeProvenance(List<DiagnosticMessage> messages)
    {
        int introduced = messages.Count(message => message.Provenance == DiagnosticProvenance.Introduced);
        int preExisting = messages.Count(message => message.Provenance == DiagnosticProvenance.PreExisting);
        int unknown = messages.Count - introduced - preExisting;
        return $"Compared with the base versions: {introduced} introduced, {preExisting} pre-existing, {unknown} unknown.";
    }

    private string DescribeOmitted(IReadOnlyList<(PowerShellFile File, string Problem)> skipped, int overLimit)
    {
        List<string> parts = [];
        if (skipped.Count > 0)
        {
            IEnumerable<string> names = skipped
                .Take(MaxListedFiles)
                .Select(item => $"{redactor.Summarize(item.File.Path, MaxFileNameLength)} ({item.Problem})");
            string more = skipped.Count > MaxListedFiles ? $" and {skipped.Count - MaxListedFiles} more" : string.Empty;
            parts.Add($"Not parsed: {string.Join(", ", names)}{more}.");
        }

        if (overLimit > 0)
        {
            parts.Add($"Not parsed because of the limit: {DiagnosticMessageList.Count(overLimit, "file")}.");
        }

        return string.Join(' ', parts);
    }

    private DiagnosticCheck CreateCheck(
        DiagnosticState state,
        string summary,
        IReadOnlyList<DiagnosticMessage>? messages = null) =>
        new(Name, state, redactor.Redact(summary.Trim()), Required: false, messages ?? []);
}
