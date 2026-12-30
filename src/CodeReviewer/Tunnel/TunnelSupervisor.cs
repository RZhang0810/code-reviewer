using System.Text;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Tunnel;

/// <summary>
/// Keeps one ngrok agent running while the application runs. It never starts a second agent, never stops one it did not
/// start, and a tunnel problem never affects the rest of the application.
/// </summary>
internal sealed class TunnelSupervisor : BackgroundService, ITunnelStatus
{
    private static readonly TimeSpan ConfirmationTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan LastLinesTimeout = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan StablePeriod = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan FirstRestartDelay = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaximumRestartDelay = TimeSpan.FromMinutes(2);

    /// <summary>Used while waiting for another agent to stop, or for a missing token or executable.</summary>
    private static readonly TimeSpan RecheckDelay = TimeSpan.FromMinutes(1);

    /// <summary>Used after ngrok rejected the token, the domain or the account.</summary>
    private static readonly TimeSpan RejectedDelay = TimeSpan.FromMinutes(15);

    private readonly ReviewerSettings _settings;
    private readonly AppPaths _paths;
    private readonly ISecretStore _secrets;
    private readonly ISecretRedactor _redactor;
    private readonly IToolLocator _tools;
    private readonly IProcessRunner _processes;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger<TunnelSupervisor> _logger;

    private volatile TunnelState _state;
    private int _restarts;

    public TunnelSupervisor(
        ReviewerSettings settings,
        AppPaths paths,
        ISecretStore secrets,
        ISecretRedactor redactor,
        IToolLocator tools,
        IProcessRunner processes,
        IHostApplicationLifetime lifetime,
        TimeProvider timeProvider,
        ILogger<TunnelSupervisor> logger)
    {
        _settings = settings;
        _paths = paths;
        _secrets = secrets;
        _redactor = redactor;
        _tools = tools;
        _processes = processes;
        _lifetime = lifetime;
        _timeProvider = timeProvider;
        _logger = logger;
        _state = new TunnelState(settings.Tunnel.Enabled ? TunnelStatus.Starting : TunnelStatus.Disabled, null);
    }

    public TunnelStatus Status => _state.Status;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_settings.Tunnel.Enabled)
        {
            _logger.LogInformation("The tunnel is disabled by Tunnel.Enabled.");
            return;
        }

        string domain = TunnelDomain.Normalize(_settings.Tunnel.Domain);
        if (!TunnelDomain.IsValid(domain))
        {
            SetState(
                TunnelStatus.Failed,
                "Tunnel.Domain is missing or not a host name. Set it with 'tunnel configure' and restart.");
            return;
        }

        try
        {
            await WaitForListenerAsync(stoppingToken);
            while (true)
            {
                TimeSpan delay = await TryRunAsync(domain, stoppingToken);
                await Task.Delay(delay, _timeProvider, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("The tunnel supervisor stopped.");
        }
    }

    /// <summary>Waits until the web server accepts connections, so the public address never leads to a closed port.</summary>
    private async Task WaitForListenerAsync(CancellationToken cancellationToken)
    {
        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        using CancellationTokenRegistration registration =
            _lifetime.ApplicationStarted.Register(() => started.TrySetResult());
        await started.Task.WaitAsync(cancellationToken);
    }

    /// <summary>Runs the agent until it ends, when nothing prevents that, and returns how long to wait before the next try.</summary>
    private async Task<TimeSpan> TryRunAsync(string domain, CancellationToken cancellationToken)
    {
        try
        {
            IReadOnlyList<int> running = NgrokProcesses.FindIds();
            if (running.Count > 0)
            {
                SetState(
                    TunnelStatus.ExternalTunnelRunning,
                    $"ngrok is already running (process {string.Join(", ", running)}). No second tunnel was started.");
                return RecheckDelay;
            }

            string reference = _settings.Tunnel.AuthtokenRef;
            string? authtoken = string.IsNullOrWhiteSpace(reference) ? null : _secrets.TryRead(reference);
            if (string.IsNullOrWhiteSpace(authtoken))
            {
                SetState(
                    TunnelStatus.Failed,
                    $"The ngrok authtoken '{reference}' (Tunnel.AuthtokenRef) is missing. Store it with 'tunnel configure'.");
                return RecheckDelay;
            }

            _redactor.Register(authtoken);
            return await RunAgentAsync(domain, authtoken, cancellationToken);
        }
        catch (ToolUnavailableException exception)
        {
            SetState(TunnelStatus.Failed, $"ngrok can't be started: {_redactor.Summarize(exception.Message)}");
            return RecheckDelay;
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            _logger.LogError(exception, "The tunnel supervisor failed to run ngrok.");
            return ScheduleRestart("ngrok could not be run");
        }
    }

    private async Task<TimeSpan> RunAgentAsync(string domain, string authtoken, CancellationToken cancellationToken)
    {
        ResolvedTool tool = _tools.Locate("ngrok");
        string configurationFile = await WriteConfigurationAsync(domain, cancellationToken);
        NgrokLogMonitor monitor = new(domain, _redactor, _timeProvider, _logger, SetState);
        ProcessRequest request = new()
        {
            FileName = tool.FileName,
            Arguments = [.. tool.PrefixArguments, "start", "--config", configurationFile, NgrokConfiguration.EndpointName],
            WorkingDirectory = _paths.DataDirectory,
            Environment = new Dictionary<string, string?>
            {
                ["NGROK_AUTHTOKEN"] = authtoken,
                ["NGROK_API_KEY"] = null
            },
            Timeout = Timeout.InfiniteTimeSpan,
            MaxOutputBytes = long.MaxValue,
            CaptureOutput = false,
            CaptureError = false,
            OnOutputLine = monitor.HandleLine
        };

        SetState(TunnelStatus.Starting, null);
        string ending;
        TimeSpan online;
        try
        {
            await using IRunningProcess process = _processes.Start(request);
            ending = await WaitForEndAsync(process, monitor, cancellationToken);
        }
        finally
        {
            online = monitor.Stop();
        }

        if (monitor.Failure.IsCompletedSuccessfully)
        {
            return ReportFailure(await monitor.Failure);
        }

        if (online >= StablePeriod)
        {
            _restarts = 0;
        }

        return ScheduleRestart(ending);
    }

    /// <summary>
    /// Writes the configuration and returns its path relative to the data directory. ngrok splits its config argument
    /// at commas, and a relative path cannot contain one from the profile directory.
    /// </summary>
    private async Task<string> WriteConfigurationAsync(string domain, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(_paths.TemporaryDirectory);
        string file = Path.Combine(_paths.TemporaryDirectory, "ngrok.yml");
        string content = NgrokConfiguration.Create(domain, _settings.Webhook.Port);
        await File.WriteAllTextAsync(file, content, new UTF8Encoding(false), cancellationToken);
        return Path.GetRelativePath(_paths.DataDirectory, file);
    }

    /// <summary>Returns when the agent exits or reports an error that a restart cannot fix.</summary>
    private async Task<string> WaitForEndAsync(
        IRunningProcess process,
        NgrokLogMonitor monitor,
        CancellationToken cancellationToken)
    {
        Task ended = Task.WhenAny(process.Completion, monitor.Failure);
        if (!await CompletesWithinAsync(ended, ConfirmationTimeout, cancellationToken))
        {
            monitor.ReportUnconfirmed();
        }

        await ended.WaitAsync(cancellationToken);
        if (!process.Completion.IsCompleted)
        {
            return "ngrok reported an error";
        }

        // The process can end just before its last log lines, which hold the reason, are delivered.
        await CompletesWithinAsync(monitor.Failure, LastLinesTimeout, cancellationToken);
        int exitCode = await process.Completion;
        if (!monitor.HasReceivedLog)
        {
            return $"ngrok stopped with exit code {exitCode} and no log. Check that it supports configuration version 3";
        }

        return monitor.LastError is string error
            ? $"ngrok stopped with exit code {exitCode}. Last error: {error}"
            : $"ngrok stopped with exit code {exitCode}";
    }

    private async Task<bool> CompletesWithinAsync(Task task, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timer = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Task first = await Task.WhenAny(task, Task.Delay(timeout, _timeProvider, timer.Token));
        cancellationToken.ThrowIfCancellationRequested();
        await timer.CancelAsync();
        return first == task;
    }

    private TimeSpan ReportFailure(NgrokFailure failure)
    {
        _restarts = 0;
        if (failure.Kind == NgrokFailureKind.RunningElsewhere)
        {
            SetState(TunnelStatus.ExternalTunnelRunning, failure.Message);
            return RecheckDelay;
        }

        SetState(TunnelStatus.Failed, failure.Message);
        return RejectedDelay;
    }

    private TimeSpan ScheduleRestart(string reason)
    {
        double factor = Math.Pow(2, Math.Min(_restarts, 10));
        _restarts++;
        TimeSpan delay = FirstRestartDelay * factor;
        delay = delay < MaximumRestartDelay ? delay : MaximumRestartDelay;
        SetState(TunnelStatus.Failed, $"{reason.TrimEnd('.')}. Next start in {delay.TotalSeconds:0} seconds.");
        return delay;
    }

    private void SetState(TunnelStatus status, string? problem)
    {
        TunnelState state = new(status, problem);
        if (_state == state)
        {
            return;
        }

        _state = state;
        if (problem is null)
        {
            _logger.LogInformation("Tunnel: {Status}.", status);
        }
        else
        {
            _logger.LogWarning("Tunnel: {Status}. {Problem}", status, problem);
        }
    }
}
