using System.Text.Json;
using CodeReviewer.Secrets;

namespace CodeReviewer.Tunnel;

/// <summary>
/// Follows the JSON log of one agent run. It reports when the endpoint goes online or drops, and completes
/// <see cref="Failure"/> on an error that needs somebody's attention. The process reader calls it line by line.
/// </summary>
internal sealed class NgrokLogMonitor(
    string domain,
    ISecretRedactor redactor,
    TimeProvider timeProvider,
    ILogger logger,
    Action<TunnelStatus, string?> report)
{
    private readonly Lock _lock = new();
    private readonly TaskCompletionSource<NgrokFailure> _failure =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    private bool _stopped;
    private bool _endpointStarted;
    private bool _online;
    private long _onlineSince;
    private TimeSpan _longestOnline;

    public Task<NgrokFailure> Failure => _failure.Task;

    /// <summary>The last sanitized error, or null.</summary>
    public string? LastError { get; private set; }

    public bool HasReceivedLog { get; private set; }

    public void HandleLine(string line)
    {
        lock (_lock)
        {
            if (_stopped || _failure.Task.IsCompleted)
            {
                return;
            }

            try
            {
                using JsonDocument document = JsonDocument.Parse(line);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    HasReceivedLog = true;
                    HandleRecord(document.RootElement);
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException)
            {
                logger.LogDebug("ngrok printed an unreadable line: {Line}", redactor.Summarize(line));
            }
        }
    }

    /// <summary>Reports that the endpoint is still not online. The lock keeps this from replacing a newer Online status.</summary>
    public void ReportUnconfirmed()
    {
        lock (_lock)
        {
            if (!_stopped && !_endpointStarted)
            {
                string error = LastError is null ? string.Empty : $" Last error: {LastError}";
                report(
                    TunnelStatus.Starting,
                    $"ngrok is running but has not reported the endpoint as online.{error}");
            }
        }
    }

    /// <summary>Ignores lines that arrive later and returns the longest time the endpoint stayed online.</summary>
    public TimeSpan Stop()
    {
        lock (_lock)
        {
            _stopped = true;
            SetOffline();
            return _longestOnline;
        }
    }

    private void HandleRecord(JsonElement record)
    {
        string message = ReadText(record, "msg") ?? string.Empty;
        string? error = ReadText(record, "err");
        if (!string.IsNullOrWhiteSpace(error) && error is not ("nil" or "<nil>"))
        {
            LastError = redactor.Summarize(error);
            if (NgrokErrors.Classify(error, redactor) is NgrokFailure failure)
            {
                _failure.TrySetResult(failure);
                return;
            }
        }

        logger.LogDebug("ngrok: {Message} {Error}", redactor.Summarize(message), redactor.Summarize(error));
        if (IsEndpointStart(record, message))
        {
            _endpointStarted = true;
            SetOnline();
        }
        else if (_endpointStarted && message.Equals("client session established", StringComparison.OrdinalIgnoreCase))
        {
            // After a dropped connection the agent restores its endpoints without announcing them again.
            SetOnline();
        }
        else if (_online && message.Contains("reconnect", StringComparison.OrdinalIgnoreCase))
        {
            SetOffline();
            report(TunnelStatus.Starting, "The connection to ngrok was lost. The agent is reconnecting.");
        }
    }

    private bool IsEndpointStart(JsonElement record, string message) =>
        message.StartsWith("started", StringComparison.OrdinalIgnoreCase)
            && Uri.TryCreate(ReadText(record, "url"), UriKind.Absolute, out Uri? url)
            && url.Host.Equals(domain, StringComparison.OrdinalIgnoreCase);

    private void SetOnline()
    {
        if (!_online)
        {
            _online = true;
            _onlineSince = timeProvider.GetTimestamp();
            LastError = null;
            report(TunnelStatus.Online, null);
        }
    }

    private void SetOffline()
    {
        if (_online)
        {
            _online = false;
            TimeSpan elapsed = timeProvider.GetElapsedTime(_onlineSince);
            _longestOnline = elapsed > _longestOnline ? elapsed : _longestOnline;
        }
    }

    private static string? ReadText(JsonElement record, string name) =>
        record.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;
}
