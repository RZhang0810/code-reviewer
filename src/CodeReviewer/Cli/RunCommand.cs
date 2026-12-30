using CodeReviewer.Dashboard;
using CodeReviewer.Hosting;
using CodeReviewer.Persistence;
using CodeReviewer.Terminal;
using CodeReviewer.Webhooks;
using Microsoft.Extensions.Hosting.WindowsServices;
using Spectre.Console;

namespace CodeReviewer.Cli;

/// <summary>Runs the webhook receiver, the workers and the tunnel until it is stopped.</summary>
internal sealed class RunCommand(AppPaths paths, ReviewerSettings settings) : ICliCommand
{
    private const string PlainOption = "--plain";
    private const string VerboseOption = "--verbose";
    private const int MaxProblems = 12;

    public string Name => "run";

    public IReadOnlyList<string> Usage { get; } =
    [
        "run            Start the reviewer with a live overview. S or Ctrl+C stops it.",
        $"run {PlainOption}    Print log lines instead of the overview.",
        $"run {VerboseOption}  Print log lines with details and stack traces."
    ];

    public async Task<int> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken)
    {
        if (ReadDisplay(arguments) is not { } display)
        {
            return CommandUsage.Reject(this);
        }

        await using WebApplication app = ReviewerWebHost.Create(paths, settings, display);
        int exitCode = await RunAsync(app, display, cancellationToken);
        if (display == HostDisplay.Dashboard && exitCode != ExitCodes.Ok)
        {
            WriteProblems(app.Services.GetRequiredService<LogBuffer>());
        }

        return exitCode;
    }

    /// <summary>Returns null when the arguments are not valid.</summary>
    private static HostDisplay? ReadDisplay(IReadOnlyList<string> arguments) => arguments switch
    {
        [] => InteractiveTerminal.IsAvailable ? HostDisplay.Dashboard : HostDisplay.Lines,
        [PlainOption] => HostDisplay.Lines,
        [VerboseOption] => HostDisplay.VerboseLines,
        _ => null
    };

    /// <summary>The overview is gone when a start or run fails, so its problems are printed again.</summary>
    private static void WriteProblems(LogBuffer log)
    {
        foreach (LogLine line in log.Read().Where(line => line.Level >= LogLevel.Warning).TakeLast(MaxProblems))
        {
            AnsiConsole.Write(new Padder(new Text(line.Text, LogStyle.Get(line.Level)), new Padding(2, 0, 2, 0)));
        }
    }

    private async Task<int> RunAsync(WebApplication app, HostDisplay display, CancellationToken cancellationToken)
    {
        ILogger logger = app.Services.GetRequiredService<ILoggerFactory>().CreateLogger(HostLogging.Category);
        try
        {
            return await RunAsync(app, logger, display, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            logger.LogInformation("Stopped during the start.");
            return ExitCodes.Ok;
        }
        catch (Exception exception)
        {
            // Logged here and not by the caller, because a service has only this log.
            logger.LogCritical(exception, "The reviewer stopped because of an error.");
            return ExitCodes.Problem;
        }
    }

    private async Task<int> RunAsync(
        WebApplication app,
        ILogger logger,
        HostDisplay display,
        CancellationToken cancellationToken)
    {
        foreach (string warning in PrivateStorage.GetAccessWarnings(paths))
        {
            logger.LogWarning("{Warning}", warning);
        }

        IProjectRegistry registry = app.Services.GetRequiredService<IProjectRegistry>();
        if (!CanWork(registry, logger))
        {
            return ExitCodes.Problem;
        }

        using HostLock? hostLock = HostLock.TryAcquire(paths);
        if (hostLock is null)
        {
            logger.LogError("Another reviewer already runs with the data directory {Directory}. Stop it first.", paths.DataDirectory);
            return ExitCodes.Problem;
        }

        if (!IsPortFree(logger))
        {
            return ExitCodes.Problem;
        }

        PrivateStorage.CreateDirectory(paths.TemporaryDirectory);
        await app.Services.GetRequiredService<IDatabase>().InitializeAsync(cancellationToken);
        app.MapGitLabWebhooks();
        await StartAsync(app, logger, cancellationToken);
        ReportStart(app, registry, logger);
        Task stopped = app.WaitForShutdownAsync(cancellationToken);
        if (display == HostDisplay.Dashboard)
        {
            await ShowDashboardAsync(app, stopped, logger);
        }

        await stopped;
        logger.LogInformation("The reviewer stopped.");
        return HasFailedService(app) ? ExitCodes.Problem : ExitCodes.Ok;
    }

    /// <summary>A problem with the screen must not stop the reviews.</summary>
    private static async Task ShowDashboardAsync(WebApplication app, Task stopped, ILogger logger)
    {
        try
        {
            DashboardScreen dashboard = app.Services.GetRequiredService<DashboardScreen>();
            await dashboard.ShowAsync(stopped, app.Lifetime.ApplicationStopping, app.Lifetime.StopApplication);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The live overview stopped. Reviews continue.");
            Console.WriteLine("The live overview stopped, but reviews continue. Press Ctrl+C to stop. Details are in the log file.");
        }
    }

    private bool CanWork(IProjectRegistry registry, ILogger logger)
    {
        foreach (SettingsProblem problem in registry.Problems)
        {
            logger.LogWarning("Setting {Setting}: {Message}", problem.Setting, problem.Message);
        }

        if (registry.Problems.Any(StartupPolicy.PreventsAllWork))
        {
            logger.LogError("The reviewer cannot start with these settings. Correct {File}.", paths.SettingsFile);
            return false;
        }

        if (registry.Projects.Count == 0)
        {
            logger.LogError("No enabled project is ready to use. Run 'projects add <alias>' or 'doctor'.");
            return false;
        }

        return true;
    }

    private bool IsPortFree(ILogger logger)
    {
        int port = settings.Webhook.Port;
        IReadOnlyList<PortListener> listeners = PortInspector.FindListeners(port);
        if (listeners.Count == 0)
        {
            return true;
        }

        logger.LogError(
            "Port {Port} (webhook.port) is already used by {Listeners}. Stop that program and start again.",
            port,
            string.Join(", ", listeners));
        return false;
    }

    private static async Task StartAsync(WebApplication app, ILogger logger, CancellationToken cancellationToken)
    {
        app.Lifetime.ApplicationStopping.Register(() => logger.LogInformation(
            "Stopping. Running reviews go back to the queue, which can take up to {Seconds} seconds.",
            ReviewerWebHost.ShutdownTimeout.TotalSeconds));
        try
        {
            await app.StartAsync(cancellationToken);
        }
        catch (Exception)
        {
            await StopQuietlyAsync(app, logger);
            throw;
        }
    }

    /// <summary>Workers that already started must put their jobs back. The error that stopped the start is what counts.</summary>
    private static async Task StopQuietlyAsync(WebApplication app, ILogger logger)
    {
        try
        {
            await app.StopAsync(CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogDebug(exception, "The incomplete start could not be undone cleanly.");
        }
    }

    private void ReportStart(WebApplication app, IProjectRegistry registry, ILogger logger)
    {
        logger.LogInformation(
            "Listening on http://127.0.0.1:{Port}{Path}. Projects: {Projects}. Data: {Directory}",
            settings.Webhook.Port,
            settings.Webhook.Path,
            string.Join(", ", registry.Projects.Select(project => project.Alias)),
            paths.DataDirectory);
        if (!WindowsServiceHelpers.IsWindowsService())
        {
            logger.LogInformation("Press Ctrl+C to stop.");
        }
    }

    /// <summary>The host stops itself when a worker fails. That must not look like a normal end.</summary>
    private static bool HasFailedService(WebApplication app) =>
        app.Services.GetServices<IHostedService>()
            .OfType<BackgroundService>()
            .Any(service => service.ExecuteTask is { IsFaulted: true });
}
