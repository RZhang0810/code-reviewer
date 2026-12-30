using CodeReviewer.Persistence;

namespace CodeReviewer.Models;

/// <summary>
/// Watches the output of one running turn. It saves a new native session ID as soon as the CLI reports it, and stops
/// the process when the session or the model is not the expected one, so no work happens in the wrong conversation.
/// </summary>
internal sealed class TurnMonitor : IDisposable
{
    private readonly AgentEventReader _reader;
    private readonly ISessionStore? _sessions;
    private readonly SessionKey _key;
    private readonly AgentInvocation _invocation;
    private readonly ILogger _logger;
    private readonly CancellationTokenSource _stop;
    private readonly Lock _gate = new();
    private bool _closed;
    private string? _expectedSessionId;
    private AgentFailure? _failure;
    private Task _saving = Task.CompletedTask;
    private Task _stopping = Task.CompletedTask;

    /// <param name="sessions">Null for a conversation that is never continued, so its ID is not saved.</param>
    public TurnMonitor(
        AgentEventReader reader,
        ISessionStore? sessions,
        SessionKey key,
        AgentInvocation invocation,
        ILogger logger,
        CancellationToken cancellationToken)
    {
        _reader = reader;
        _sessions = sessions;
        _key = key;
        _invocation = invocation;
        _logger = logger;
        _expectedSessionId = invocation.ResumeSessionId;
        _stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    }

    /// <summary>Cancelled by the caller's token and when this monitor stops the turn.</summary>
    public CancellationToken StopToken => _stop.Token;

    /// <summary>Why the monitor stopped the turn, or null. Read it after <see cref="CompleteAsync"/>.</summary>
    public AgentFailure? Failure => Volatile.Read(ref _failure);

    /// <summary>Handles one output line. The process runner calls it in order from its reading loop.</summary>
    public void ReadLine(string line)
    {
        lock (_gate)
        {
            if (_closed || Failure is not null)
            {
                return;
            }

            _reader.Read(line);
            CheckSession(_reader.SessionId);
            CheckModel(_reader.Model);
        }
    }

    /// <summary>
    /// Ignores further output and waits until a reported session ID is saved. Call it after the process ended for any
    /// reason, including cancellation, so the next turn finds the session.
    /// </summary>
    public async Task CompleteAsync()
    {
        lock (_gate)
        {
            _closed = true;
        }

        await _saving;
        await _stopping;
    }

    public void Dispose() => _stop.Dispose();

    private void CheckSession(string? reported)
    {
        if (reported is null || reported.Equals(_expectedSessionId, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (_expectedSessionId is not null)
        {
            _logger.LogError(
                "{Agent} answered in session {ReportedSession} instead of {ExpectedSession}.",
                _key.AgentKey,
                reported,
                _expectedSessionId);
            Stop(new AgentFailure(AgentTurnStatus.SessionFailure, "The CLI did not continue the saved session."));
            return;
        }

        // All three CLIs use UUIDs. Codex would treat any other value as a session name on resume and could start a
        // new session when no name matches.
        if (!Guid.TryParseExact(reported, "D", out _))
        {
            Stop(new AgentFailure(AgentTurnStatus.SessionFailure, "The CLI reported a session ID that cannot be resumed."));
            return;
        }

        // The save runs elsewhere because this callback must not block the output loop. It ignores cancellation: the
        // native session exists from now on, so its ID must survive a cancelled turn.
        _expectedSessionId = reported;
        if (_sessions is not null)
        {
            _saving = Task.Run(() => SaveAsync(_sessions, reported));
        }
    }

    private async Task SaveAsync(ISessionStore sessions, string sessionId)
    {
        try
        {
            await sessions.CreateAsync(
                _key,
                _invocation.Agent.Settings.Cli,
                sessionId,
                _invocation.LaunchDirectory,
                CancellationToken.None);
        }
        catch (Exception exception)
        {
            _logger.LogError(
                exception,
                "Could not save session {Session} of {Agent} for {MergeRequest}.",
                sessionId,
                _key.AgentKey,
                _key.MergeRequest);
            Stop(new AgentFailure(AgentTurnStatus.SessionFailure, "The new session could not be saved, so the turn was stopped."));
        }
    }

    private void CheckModel(string? reported)
    {
        if (reported is null || ModelIdentity.IsSame(_invocation.Agent.Model, reported))
        {
            return;
        }

        _logger.LogError(
            "{Agent} uses model {ReportedModel} instead of {RequestedModel}.",
            _key.AgentKey,
            reported,
            _invocation.Agent.Model);
        Stop(new AgentFailure(AgentTurnStatus.Unavailable, "The CLI switched to a different model than requested."));
    }

    /// <summary>The first reason wins. Only that caller cancels, so <see cref="_stopping"/> is written once.</summary>
    private void Stop(AgentFailure failure)
    {
        if (Interlocked.CompareExchange(ref _failure, failure, null) is null)
        {
            _stopping = _stop.CancelAsync();
        }
    }
}
