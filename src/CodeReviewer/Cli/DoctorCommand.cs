using CodeReviewer.Secrets;

namespace CodeReviewer.Cli;

/// <summary>Checks the local setup and, unless told otherwise, reads from GitLab. It runs no model and no tunnel.</summary>
internal sealed class DoctorCommand(
    SetupChecks setup,
    ToolChecks tools,
    GitLabChecks gitLab,
    ISecretRedactor redactor) : ICliCommand
{
    private const string OfflineOption = "--offline";

    public string Name => "doctor";

    public IReadOnlyList<string> Usage { get; } =
        [$"doctor [{OfflineOption}]  Check settings, tools, agents and projects. {OfflineOption} skips GitLab."];

    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        bool offline = arguments is [OfflineOption];
        if (arguments.Count > 0 && !offline)
        {
            return CommandUsage.Reject(this);
        }

        DoctorReport report = new(redactor);
        report.Begin("Setup");
        await RunAsync(report, "settings", () => setup.CheckSettings(report));
        await RunAsync(report, "secrets", () => setup.CheckSecrets(report));
        await RunAsync(report, "database", () => setup.CheckDatabaseAsync(report, cancellationToken));
        await RunAsync(report, "port", () => setup.CheckPortAndTunnel(report));
        report.Begin("Tools and agents");
        await RunAsync(report, "tools", () => tools.CheckTools(report));
        await RunAsync(report, "agents", () => tools.CheckAgentsAsync(report, cancellationToken));
        await RunAsync(report, "builds", () => tools.CheckBuildsAsync(report, cancellationToken));
        report.Begin("GitLab");
        if (offline)
        {
            report.Info("GitLab", $"Not checked because of {OfflineOption}.");
        }
        else
        {
            await RunAsync(report, "GitLab", () => gitLab.CheckAsync(report, cancellationToken));
        }

        report.Finish();
        return report.Failures == 0 ? ExitCodes.Ok : ExitCodes.Problem;
    }

    private static Task RunAsync(DoctorReport report, string subject, Action check) =>
        RunAsync(report, subject, () =>
        {
            check();
            return Task.CompletedTask;
        });

    /// <summary>One check that breaks must not hide the results of the others.</summary>
    private static async Task RunAsync(DoctorReport report, string subject, Func<Task> check)
    {
        try
        {
            await check();
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            report.Fail(subject, $"{exception.Message} ({exception.GetType().Name})");
        }
    }
}
