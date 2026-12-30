using System.Text.Json;
using CodeReviewer.Checkout;
using CodeReviewer.Persistence;
using CodeReviewer.Processes;
using CodeReviewer.Secrets;

namespace CodeReviewer.Models;

/// <summary>Runs one turn in one CLI process. The caller holds the session lock and a process slot.</summary>
internal sealed class AgentTurnExecutor(
    IEnumerable<IAgentAdapter> adapters,
    IToolLocator tools,
    IProcessRunner processes,
    ICheckoutManager checkouts,
    ISessionStore sessions,
    ISecretRedactor redactor,
    AppPaths paths,
    ReviewerSettings settings,
    TimeProvider timeProvider,
    ILogger<AgentTurnExecutor> logger)
{
    private const int MaxLoggedDetail = 1000;
    private const int MaxErrorOutput = 8000;
    private const long MaxAnswerFileBytes = 16 * 1024 * 1024;

    private readonly Dictionary<AgentCli, IAgentAdapter> _adapters = adapters.ToDictionary(adapter => adapter.Cli);

    public AgentSettingsReport DescribeRequest(AgentTurnRequest request, ResolvedAgent agent) => new(
        agent.Model,
        request.Effort,
        agent.Settings.ContextWindow,
        _adapters[agent.Settings.Cli].AccessMode);

    public async Task<AgentTurnReport> ExecuteAsync(
        AgentTurnRequest request,
        ResolvedAgent agent,
        SessionKey key,
        CancellationToken cancellationToken)
    {
        IAgentAdapter adapter = _adapters[agent.Settings.Cli];
        string launchDirectory = checkouts.GetLayout(request.MergeRequest).LaunchDirectory;
        if (FindSetupProblem(adapter, agent, launchDirectory) is { } setupProblem)
        {
            return CreateFailure(request, agent, setupProblem);
        }

        using TurnDirectory turn = new(paths.TemporaryDirectory, logger);
        string schema = Minify(request.JsonSchema);
        await File.WriteAllTextAsync(turn.SchemaFile, schema, cancellationToken);

        // A fresh request can retire the session at any time before this turn starts, so look it up last.
        AgentSession? session = request.NewSession ? null : await sessions.GetActiveAsync(key, cancellationToken);
        AgentInvocation invocation = new()
        {
            Agent = agent,
            LaunchDirectory = launchDirectory,
            Prompt = request.Prompt,
            Schema = schema,
            SchemaFile = turn.SchemaFile,
            LastMessageFile = turn.LastMessageFile,
            ResumeSessionId = session?.NativeSessionId
        };
        return adapter.FindProblem(invocation) is { } problem
            ? CreateFailure(request, agent, problem)
            : await RunAsync(request, adapter, key, invocation, cancellationToken);
    }

    private async Task<AgentTurnReport> RunAsync(
        AgentTurnRequest request,
        IAgentAdapter adapter,
        SessionKey key,
        AgentInvocation invocation,
        CancellationToken cancellationToken)
    {
        TimeSpan timeLeft = request.Deadline - timeProvider.GetUtcNow();
        TimeSpan timeout = request.Timeout < timeLeft ? request.Timeout : timeLeft;
        if (timeout <= TimeSpan.Zero)
        {
            AgentFailure late = new(AgentTurnStatus.TimedOut, "The deadline passed before the turn could start.");
            return CreateFailure(request, invocation.Agent, late);
        }

        AgentEventReader reader = adapter.CreateReader();
        using TurnMonitor monitor = new(reader, request.NewSession ? null : sessions, key, invocation, logger, cancellationToken);
        ProcessRequest process = CreateProcess(adapter, invocation, timeout, monitor);
        logger.LogInformation(
            "{Agent} {Role} turn started for {MergeRequest} in a {SessionKind} session with effort {Effort}.",
            key.AgentKey,
            key.Role,
            key.MergeRequest,
            invocation.ResumeSessionId is null ? "new" : "saved",
            request.Effort);

        long started = timeProvider.GetTimestamp();
        ProcessResult? result = await RunProcessAsync(process, monitor, cancellationToken);
        TimeSpan duration = timeProvider.GetElapsedTime(started);

        (AgentFailure? failure, string? json) = Evaluate(invocation, reader, monitor.Failure, result);
        AgentTurnReport report = CreateReport(request, invocation.Agent, reader, failure, json, duration);
        LogOutcome(key, reader, report.Result, result);
        return report;
    }

    /// <summary>Returns null when the monitor stopped the process.</summary>
    private async Task<ProcessResult?> RunProcessAsync(
        ProcessRequest process,
        TurnMonitor monitor,
        CancellationToken cancellationToken)
    {
        try
        {
            return await processes.RunAsync(process, monitor.StopToken);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            await monitor.CompleteAsync();
        }
    }

    private ProcessRequest CreateProcess(
        IAgentAdapter adapter,
        AgentInvocation invocation,
        TimeSpan timeout,
        TurnMonitor monitor)
    {
        ResolvedTool tool = tools.Locate(adapter.ToolName);
        return new ProcessRequest
        {
            FileName = tool.FileName,
            Arguments = [.. tool.PrefixArguments, .. adapter.CreateArguments(invocation)],
            WorkingDirectory = invocation.LaunchDirectory,
            Environment = adapter.CreateEnvironment(invocation.Agent.ProfileDirectory),
            StandardInput = adapter.CreateInput(invocation.Prompt),
            Timeout = timeout,
            MaxOutputBytes = settings.Limits.MaxProcessOutputMegabytes * 1024L * 1024L,
            OnOutputLine = monitor.ReadLine,
            CaptureOutput = false
        };
    }

    private AgentFailure? FindSetupProblem(IAgentAdapter adapter, ResolvedAgent agent, string launchDirectory)
    {
        // A CLI would create a missing profile and then appear signed out.
        if (!Directory.Exists(agent.ProfileDirectory))
        {
            logger.LogError("The profile directory {Directory} of {Agent} does not exist.", agent.ProfileDirectory, agent.Key);
            return new AgentFailure(AgentTurnStatus.Unavailable, "The configured CLI profile directory does not exist.");
        }

        if (adapter.FindProfileProblem(agent.ProfileDirectory) is { } profileProblem)
        {
            return new AgentFailure(AgentTurnStatus.Unavailable, profileProblem);
        }

        if (LaunchDirectoryGuard.FindConfiguration(launchDirectory) is { } name)
        {
            logger.LogError(
                "{Name} in {Directory} would change how the agents run. Check it and remove it to continue.",
                name,
                launchDirectory);
            return new AgentFailure(
                AgentTurnStatus.Unavailable,
                "The launch directory contains agent configuration that must be removed first. See the local log.");
        }

        return null;
    }

    /// <summary>Returns the first failure, or the JSON object of the answer.</summary>
    private static (AgentFailure? Failure, string? Json) Evaluate(
        AgentInvocation invocation,
        AgentEventReader reader,
        AgentFailure? stopped,
        ProcessResult? process)
    {
        AgentFailure? failure = stopped ?? FindRunFailure(invocation, reader, process);
        if (failure is not null)
        {
            return (failure, null);
        }

        string? answer = reader.Answer ?? ReadLastMessage(invocation.LastMessageFile);
        return AnswerJson.TryExtract(answer, out string? json)
            ? (null, json)
            : (new AgentFailure(AgentTurnStatus.InvalidOutput, "The final answer is missing or is not a JSON object."), null);
    }

    private static AgentFailure? FindRunFailure(AgentInvocation invocation, AgentEventReader reader, ProcessResult? process)
    {
        if (process is null)
        {
            return new AgentFailure(AgentTurnStatus.Failed, "The turn was stopped before it finished.");
        }

        // After a successful final event a CLI can still fail on exit or wait for background work until the timeout.
        if (reader.Completed)
        {
            return reader.SessionId is null
                ? new AgentFailure(AgentTurnStatus.SessionFailure, "The CLI did not report a session ID.")
                : null;
        }

        if (process.TimedOut)
        {
            return new AgentFailure(AgentTurnStatus.TimedOut, "The model did not finish within the time limit.");
        }

        return AgentFailureClassifier.Classify(reader.Error)
            ?? AgentFailureClassifier.Classify(GetErrorOutput(process))
            ?? CreateUnknownFailure(invocation, reader, process);
    }

    private static AgentFailure CreateUnknownFailure(
        AgentInvocation invocation,
        AgentEventReader reader,
        ProcessResult process)
    {
        if (invocation.ResumeSessionId is not null && reader.SessionId is null)
        {
            return new AgentFailure(AgentTurnStatus.SessionFailure, "The CLI did not resume the saved session.");
        }

        if (process.OutputTruncated)
        {
            return new AgentFailure(AgentTurnStatus.InvalidOutput, "The CLI output exceeded the configured limit.");
        }

        return process.Succeeded
            ? new AgentFailure(AgentTurnStatus.InvalidOutput, "The CLI ended without a final answer.")
            : new AgentFailure(AgentTurnStatus.Failed, "The CLI reported an error. See the local log.");
    }

    /// <summary>Reads the answer file that Codex writes in addition to its events.</summary>
    private static string? ReadLastMessage(string path)
    {
        FileInfo file = new(path);
        return file.Exists && file.Length <= MaxAnswerFileBytes ? File.ReadAllText(path) : null;
    }

    private AgentTurnReport CreateFailure(AgentTurnRequest request, ResolvedAgent agent, AgentFailure failure) =>
        new(new AgentTurnResult
        {
            Status = failure.Status,
            Problem = failure.Problem,
            Requested = DescribeRequest(request, agent)
        });

    private AgentTurnReport CreateReport(
        AgentTurnRequest request,
        ResolvedAgent agent,
        AgentEventReader reader,
        AgentFailure? failure,
        string? json,
        TimeSpan duration)
    {
        AgentTurnResult result = new()
        {
            Status = failure?.Status ?? AgentTurnStatus.Succeeded,
            Json = json,
            Problem = failure?.Problem,
            Requested = DescribeRequest(request, agent),
            Effective = DescribeEffective(request, agent, reader),
            Duration = duration
        };
        return new AgentTurnReport(result)
        {
            InputTokens = reader.InputTokens,
            CachedInputTokens = reader.CachedInputTokens,
            OutputTokens = reader.OutputTokens
        };
    }

    private static AgentSettingsReport? DescribeEffective(AgentTurnRequest request, ResolvedAgent agent, AgentEventReader reader)
    {
        bool modelConfirmsEffort = agent.ModelNamesEffort
            && reader.Model is not null
            && ModelIdentity.NamesEffort(reader.Model, agent.Effort);
        string? effort = reader.Effort ?? (modelConfirmsEffort ? request.Effort : null);
        AgentSettingsReport report = new(reader.Model, effort, reader.ContextWindow, reader.AccessMode);
        return report == new AgentSettingsReport(null, null, null, null) ? null : report;
    }

    private void LogOutcome(
        SessionKey key,
        AgentEventReader reader,
        AgentTurnResult result,
        ProcessResult? process)
    {
        AgentSettingsReport? effective = result.Effective;
        logger.LogInformation(
            "{Agent} {Role} turn for {MergeRequest} ended as {Status} after {Duration:hh\\:mm\\:ss}. Confirmed by the CLI: "
            + "model {Model}, effort {Effort}, context window {ContextWindow}, access {AccessMode}.",
            key.AgentKey,
            key.Role,
            key.MergeRequest,
            result.Status,
            result.Duration,
            effective?.Model ?? "unconfirmed",
            effective?.Effort ?? "unconfirmed",
            effective?.ContextWindow?.ToString() ?? "unconfirmed",
            effective?.AccessMode ?? "unconfirmed");
        LogReducedSettings(key, result);
        LogDetail(key, reader, result, process);
    }

    private void LogDetail(SessionKey key, AgentEventReader reader, AgentTurnResult result, ProcessResult? process)
    {
        string detail = redactor.Summarize($"{reader.Error} {GetErrorOutput(process)}", MaxLoggedDetail);
        if (!result.Succeeded || process is not { ExitCode: 0 })
        {
            logger.LogWarning(
                result.Succeeded ? default : LogEvents.AgentTurnFailed,
                "{Agent} {Role} for {MergeRequest}: {Problem} Exit code {ExitCode}. {Detail}",
                key.AgentKey,
                key.Role,
                key.MergeRequest,
                result.Problem ?? "The answer is complete, but the CLI did not exit cleanly.",
                process?.ExitCode,
                detail);
        }
        else if (!string.IsNullOrWhiteSpace(detail))
        {
            // Claude, for example, only warns here when it ignores an effort and uses the default.
            logger.LogInformation(
                "{Agent} {Role} for {MergeRequest} reported: {Detail}",
                key.AgentKey,
                key.Role,
                key.MergeRequest,
                detail);
        }
    }

    private void LogReducedSettings(SessionKey key, AgentTurnResult result)
    {
        if (result.Effective?.ContextWindow < result.Requested.ContextWindow)
        {
            logger.LogWarning(
                "{Agent} has a context window of {Effective} tokens instead of {Requested}.",
                key.AgentKey,
                result.Effective.ContextWindow,
                result.Requested.ContextWindow);
        }

        if (result.Effective?.AccessMode is { } access && access != result.Requested.AccessMode)
        {
            logger.LogWarning(
                "{Agent} runs with access mode {Effective} instead of {Requested}.",
                key.AgentKey,
                access,
                result.Requested.AccessMode);
        }
    }

    private static string GetErrorOutput(ProcessResult? process)
    {
        string output = process?.StandardError ?? string.Empty;
        return output.Length <= MaxErrorOutput ? output : output[^MaxErrorOutput..];
    }

    private static string Minify(string schema)
    {
        using JsonDocument document = JsonDocument.Parse(schema);
        return JsonSerializer.Serialize(document.RootElement, JsonDefaults.Compact);
    }
}
