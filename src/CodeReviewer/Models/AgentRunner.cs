using CodeReviewer.Persistence;
using CodeReviewer.Processes;

namespace CodeReviewer.Models;

/// <summary>Orders turns: one at a time per session, and a limited number of model processes for all agents.</summary>
internal sealed class AgentRunner(
    AgentTurnExecutor executor,
    IReviewStore reviews,
    ISessionStore sessions,
    AgentActivity activity,
    ReviewerSettings settings,
    TimeProvider timeProvider,
    ILogger<AgentRunner> logger) : IAgentRunner
{
    private const string CancelledStatus = "Cancelled";

    /// <summary>Longest delay used for a timer. Real deadlines are hours away.</summary>
    private static readonly TimeSpan MaxWait = TimeSpan.FromDays(30);

    private readonly KeyedLock<SessionKey> _sessions = new();
    private readonly SemaphoreSlim _nonDispatcherSlots = new(Math.Max(1, settings.Limits.ConcurrentModelProcesses - 1));
    private readonly SemaphoreSlim _slots = new(Math.Max(1, settings.Limits.ConcurrentModelProcesses));

    public async Task<AgentTurnResult> RunAsync(AgentTurnRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        DateTimeOffset startedAt = timeProvider.GetUtcNow();
        if (ResolvedAgent.TryCreate(settings.Models, request.AgentKey, request.Effort) is not { } agent)
        {
            AgentSettingsReport unknown = new(null, request.Effort, null, null);
            AgentFailure failure = new(AgentTurnStatus.Unavailable, "The agent has no complete configuration.");
            return await RecordAsync(request, CreateReport(unknown, failure), startedAt);
        }

        AgentTurnReport report;
        activity.Wait(request, agent.Settings.DisplayName);
        try
        {
            report = await RunInOrderAsync(request, agent, cancellationToken);
            activity.Finish(request, report.Result.Succeeded, report.Result.Problem);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            activity.Finish(request, succeeded: false, "cancelled");
            AgentTurnRecord record = CreateRecord(
                request,
                executor.DescribeRequest(request, agent),
                CancelledStatus,
                startedAt);
            await SaveAsync(record with { Duration = timeProvider.GetUtcNow() - startedAt });
            throw;
        }

        return await RecordAsync(request, report, startedAt);
    }

    /// <summary>
    /// Takes the session before any process permits. With two or more slots, long reviewer and verifier turns
    /// leave at least one slot for dispatchers. All waits share the turn's deadline.
    /// </summary>
    private async Task<AgentTurnReport> RunInOrderAsync(
        AgentTurnRequest request,
        ResolvedAgent agent,
        CancellationToken cancellationToken)
    {
        AgentSettingsReport requested = executor.DescribeRequest(request, agent);
        TimeSpan timeLeft = request.Deadline - timeProvider.GetUtcNow();
        AgentFailure late = new(
            AgentTurnStatus.TimedOut,
            "The deadline passed while the turn waited for its session or a free process slot.");
        if (timeLeft <= TimeSpan.Zero)
        {
            return CreateReport(requested, late);
        }

        SessionKey key = new(request.MergeRequest, agent.Key, agent.ProfileDirectory, request.Role);
        using CancellationTokenSource deadline = new(timeLeft < MaxWait ? timeLeft : MaxWait, timeProvider);
        using CancellationTokenSource waiting =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using IDisposable session = await _sessions.AcquireAsync(key, waiting.Token);
            bool needsPermit = request.Role != AgentRole.Dispatcher;
            if (needsPermit)
            {
                await _nonDispatcherSlots.WaitAsync(waiting.Token);
            }

            try
            {
                await _slots.WaitAsync(waiting.Token);
                try
                {
                    activity.Start(request);
                    return await ExecuteAsync(request, agent, key, requested, cancellationToken);
                }
                finally
                {
                    _slots.Release();
                }
            }
            finally
            {
                if (needsPermit)
                {
                    _nonDispatcherSlots.Release();
                }
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return CreateReport(requested, late);
        }
    }

    private async Task<AgentTurnReport> ExecuteAsync(
        AgentTurnRequest request,
        ResolvedAgent agent,
        SessionKey key,
        AgentSettingsReport requested,
        CancellationToken cancellationToken)
    {
        try
        {
            if (request.JobId is null)
            {
                key = await sessions.CaptureResetAsync(key, cancellationToken);
            }

            return await executor.ExecuteAsync(request, agent, key, cancellationToken);
        }
        catch (ToolUnavailableException exception)
        {
            logger.LogError(exception, "The {Tool} CLI for {Agent} cannot start.", exception.Tool, agent.Key);
            return CreateReport(requested, new AgentFailure(AgentTurnStatus.Unavailable, "The CLI is missing or cannot start."));
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            logger.LogError(exception, "The {Agent} turn for {MergeRequest} failed.", agent.Key, request.MergeRequest);
            return CreateReport(requested, new AgentFailure(AgentTurnStatus.Failed, "The turn failed locally. See the local log."));
        }
    }

    private static AgentTurnReport CreateReport(AgentSettingsReport requested, AgentFailure failure) =>
        new(new AgentTurnResult { Status = failure.Status, Problem = failure.Problem, Requested = requested });

    private async Task<AgentTurnResult> RecordAsync(AgentTurnRequest request, AgentTurnReport report, DateTimeOffset startedAt)
    {
        AgentTurnResult result = report.Result;
        AgentTurnRecord record = CreateRecord(request, result.Requested, result.Status.ToString(), startedAt) with
        {
            Effective = result.Effective,
            InputTokens = report.InputTokens,
            CachedInputTokens = report.CachedInputTokens,
            OutputTokens = report.OutputTokens,
            Duration = result.Duration,
            Problem = result.Problem
        };
        await SaveAsync(record);
        return result;
    }

    private static AgentTurnRecord CreateRecord(
        AgentTurnRequest request,
        AgentSettingsReport requested,
        string status,
        DateTimeOffset startedAt) => new(
            request.JobId,
            request.MergeRequest,
            request.AgentKey,
            request.Role.ToString(),
            status,
            requested,
            null,
            null,
            null,
            null,
            startedAt,
            TimeSpan.Zero,
            null);

    /// <summary>Usage is only a statistic. Losing one record must not discard a finished answer.</summary>
    private async Task SaveAsync(AgentTurnRecord record)
    {
        try
        {
            await reviews.SaveTurnAsync(record, CancellationToken.None);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Could not record the {Agent} turn for {MergeRequest}.", record.AgentKey, record.MergeRequest);
        }
    }
}
