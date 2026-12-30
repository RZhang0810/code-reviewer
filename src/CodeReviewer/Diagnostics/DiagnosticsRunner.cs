using CodeReviewer.Checkout;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Diagnostics;

/// <summary>Runs every check on exported copies of the pinned commits and turns failures into skipped checks.</summary>
internal sealed class DiagnosticsRunner(
    DotNetBuildCheck buildCheck,
    PowerShellSyntaxCheck powerShellCheck,
    DockerEngine docker,
    ISourceInspector inspector,
    AppPaths paths,
    ReviewerSettings settings,
    ISecretRedactor redactor,
    ILogger<DiagnosticsRunner> logger) : IDiagnosticsRunner
{
    public async Task<DiagnosticsReport> RunAsync(
        ProjectContext project,
        ICheckoutLease lease,
        ChangeSet changes,
        string baseSha,
        CancellationToken cancellationToken)
    {
        await using DiagnosticsWorkspace workspace =
            new(paths.TemporaryDirectory, lease, inspector, redactor, logger);

        bool buildRequired = project.Settings.RequireBuild;
        DiagnosticCheck build = await GuardAsync(
            DotNetBuildCheck.Name,
            buildRequired,
            lease.MergeRequest,
            () => buildCheck.RunAsync(changes, baseSha, buildRequired, workspace, cancellationToken),
            cancellationToken);
        DiagnosticCheck powerShell = await GuardAsync(
            PowerShellSyntaxCheck.Name,
            required: false,
            lease.MergeRequest,
            () => powerShellCheck.RunAsync(changes, baseSha, workspace, cancellationToken),
            cancellationToken);
        return new DiagnosticsReport([build, powerShell]);
    }

    public async Task<string> DescribeAvailabilityAsync(CancellationToken cancellationToken)
    {
        DockerStatus status = await docker.InspectAsync(cancellationToken);
        string image = settings.Build.DotNetImage;
        List<string> parts =
        [
            status.Usable
                ? $"Docker is running and the image {image} is available."
                : $"{status.Problem} Configured image: {image}."
        ];
        if (!Directory.Exists(BuildContainer.ResolvePackageCache(settings.Build)))
        {
            parts.Add("The configured NuGet package folder (Build.NuGetPackagesDirectory) does not exist.");
        }

        if (!settings.Build.Enabled)
        {
            parts.Add("Builds are turned off in the settings (Build.Enabled).");
        }

        return string.Join(' ', parts);
    }

    private async Task<DiagnosticCheck> GuardAsync(
        string name,
        bool required,
        MergeRequestKey mergeRequest,
        Func<Task<DiagnosticCheck>> run,
        CancellationToken cancellationToken)
    {
        try
        {
            return await run();
        }
        catch (Exception exception)
        {
            cancellationToken.ThrowIfCancellationRequested();
            logger.LogWarning(
                "The {Check} check of {MergeRequest} could not run: {ErrorType}: {Error}",
                name,
                mergeRequest,
                exception.GetType().Name,
                redactor.Summarize(exception.Message));
            string reason = exception is ToolUnavailableException tool
                ? $"The required tool '{tool.Tool}' is not available."
                : "The check stopped because of a local error. The reviewer's log has the details.";
            return new DiagnosticCheck(name, DiagnosticState.Skipped, reason, required, []);
        }
    }
}
