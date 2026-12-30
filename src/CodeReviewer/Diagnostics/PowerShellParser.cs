using System.Globalization;
using System.Text.Json;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Diagnostics;

/// <summary>Parses exported PowerShell files with a trusted script in a separate process that loads no profile.</summary>
internal sealed class PowerShellParser(IProcessRunner processes, IToolLocator tools, ISecretRedactor redactor)
{
    public const int MaxErrorsPerFile = 50;

    private static readonly TimeSpan ParseTimeout = TimeSpan.FromMinutes(5);

    /// <summary>Throws when PowerShell is missing, fails or times out.</summary>
    /// <param name="files">Files with repository-relative paths at the given commit.</param>
    public async Task<PowerShellParseResult> ParseAsync(
        IReadOnlyList<PowerShellFile> files,
        string sha,
        DiagnosticsWorkspace workspace,
        CancellationToken cancellationToken)
    {
        string root = await workspace.ExportAsync(sha, cancellationToken);
        List<PowerShellFile> safe = [];
        List<(PowerShellFile File, string Problem)> skipped = [];
        foreach (PowerShellFile file in files)
        {
            (string? fullPath, string? problem) =
                await PowerShellSourceGuard.CheckAsync(root, file.Path, cancellationToken);
            if (fullPath is null)
            {
                skipped.Add((file, problem ?? "not readable"));
            }
            else
            {
                safe.Add(file with { Path = fullPath });
            }
        }

        List<PowerShellSyntaxError> errors = safe.Count == 0
            ? []
            : await RunScriptAsync(safe, workspace, cancellationToken);
        return new PowerShellParseResult(safe.Select(file => file.Id).ToHashSet(), errors, skipped);
    }

    private async Task<List<PowerShellSyntaxError>> RunScriptAsync(
        List<PowerShellFile> files,
        DiagnosticsWorkspace workspace,
        CancellationToken cancellationToken)
    {
        string directory = workspace.CreateDirectory("parse");
        string script = Path.Combine(directory, "parse.ps1");
        string manifest = Path.Combine(directory, "files.json");
        string result = Path.Combine(directory, "errors.json");
        await EmbeddedScript.WriteAsync("parse-powershell.ps1", script, cancellationToken);
        await File.WriteAllTextAsync(
            manifest,
            JsonSerializer.Serialize(files, JsonDefaults.Compact),
            cancellationToken);

        ResolvedTool pwsh = tools.Locate("pwsh");
        ProcessRequest request = new()
        {
            FileName = pwsh.FileName,
            Arguments =
            [
                .. pwsh.PrefixArguments,
                "-NoLogo", "-NoProfile", "-NonInteractive",
                "-ExecutionPolicy", "Bypass",
                "-File", script,
                "-ManifestPath", manifest,
                "-ResultPath", result,
                "-MaxErrorsPerFile", MaxErrorsPerFile.ToString(CultureInfo.InvariantCulture)
            ],
            WorkingDirectory = directory,
            Environment = new Dictionary<string, string?>
            {
                ["POWERSHELL_TELEMETRY_OPTOUT"] = "1",
                ["POWERSHELL_UPDATECHECK"] = "Off"
            },
            Timeout = ParseTimeout
        };
        ProcessResult process = await processes.RunAsync(request, cancellationToken);
        if (!process.Succeeded || !File.Exists(result))
        {
            string reason = process.TimedOut ? "timed out" : $"ended with code {process.ExitCode}";
            throw new InvalidOperationException(
                $"The PowerShell parser {reason}: {redactor.Summarize(process.StandardError)}");
        }

        await using FileStream stream = File.OpenRead(result);
        return await JsonSerializer.DeserializeAsync<List<PowerShellSyntaxError>>(
            stream,
            JsonDefaults.Compact,
            cancellationToken) ?? [];
    }
}
