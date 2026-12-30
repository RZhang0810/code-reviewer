using System.Diagnostics.CodeAnalysis;
using CodeReviewer.Persistence;
using Microsoft.Net.Http.Headers;

namespace CodeReviewer.Webhooks;

/// <summary>
/// Receives GitLab deliveries. It authenticates the exact body, stores a minimal inbox entry and answers. Nothing here
/// calls GitLab, a model or another process, and no response explains why a delivery was refused.
/// </summary>
internal sealed class WebhookEndpoint(
    ReviewerSettings settings,
    IProjectRegistry registry,
    DeliveryAuthenticator authenticator,
    GitLabEventParser parser,
    IInboxStore inbox,
    InboxSignal inboxSignal,
    TimeProvider timeProvider,
    ILogger<WebhookEndpoint> logger)
{
    public const string RouteKeyParameter = "routeKey";

    private const int MaxConcurrentRequests = 16;
    private const string RetryAfterSeconds = "30";
    private static readonly TimeSpan SlotTimeout = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan BodyTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan StorageTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan RefusalLogInterval = TimeSpan.FromMinutes(1);

    private readonly SemaphoreSlim _slots = new(MaxConcurrentRequests, MaxConcurrentRequests);
    private readonly Lock _refusalLock = new();
    private readonly Dictionary<(string Reason, string? Project), (long LoggedAt, long Suppressed)> _refusals = [];

    public async Task HandleAsync(HttpContext context)
    {
        try
        {
            int statusCode = await ProcessAsync(context);
            if (statusCode is StatusCodes.Status408RequestTimeout
                or StatusCodes.Status413PayloadTooLarge
                or StatusCodes.Status415UnsupportedMediaType)
            {
                LogRefusal($"HTTP {statusCode} before authentication");
            }

            Respond(context, statusCode);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The sender is gone, so there is nobody to answer.
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Webhook request failed unexpectedly.");
            Respond(context, StatusCodes.Status503ServiceUnavailable);
        }
    }

    private async Task<int> ProcessAsync(HttpContext context)
    {
        if (!HasJsonContent(context.Request))
        {
            return StatusCodes.Status415UnsupportedMediaType;
        }

        if (context.Request.ContentLength > settings.Webhook.MaxBodyBytes)
        {
            return StatusCodes.Status413PayloadTooLarge;
        }

        if (!await _slots.WaitAsync(SlotTimeout, context.RequestAborted))
        {
            LogRefusal($"{MaxConcurrentRequests} other requests are in progress");
            return StatusCodes.Status503ServiceUnavailable;
        }

        try
        {
            BodyReadResult body = await RequestBodyReader.ReadAsync(
                context,
                settings.Webhook.MaxBodyBytes,
                BodyTimeout,
                timeProvider);
            return body.Content is ReadOnlyMemory<byte> content
                ? await ReceiveAsync(context, content)
                : body.FailureStatusCode;
        }
        finally
        {
            _slots.Release();
        }
    }

    private async Task<int> ReceiveAsync(HttpContext context, ReadOnlyMemory<byte> body)
    {
        if (!TrySelectProject(context, body.Span, out ProjectContext? project))
        {
            LogRefusal("No single configured project matches the request");
            return StatusCodes.Status401Unauthorized;
        }

        DeliveryIdentity delivery = authenticator.Authenticate(project, context.Request.Headers, body.Span);
        if (!delivery.IsAuthentic)
        {
            LogRefusal("Authentication failed", project.Alias);
            return StatusCodes.Status401Unauthorized;
        }

        if (delivery.Key is null)
        {
            logger.LogWarning("Webhook {Project} rejected: the delivery has no usable ID.", project.Alias);
            return StatusCodes.Status400BadRequest;
        }

        WebhookEvent received = parser.Parse(project, delivery.Key, body);
        switch (received.Result)
        {
            case WebhookEventResult.Store when received.Entry is not null:
                return await StoreAsync(project, received.Kind, received.Entry);

            case WebhookEventResult.Ignored:
                logger.LogDebug("Webhook {Project} {Event}: ignored.", project.Alias, received.Kind);
                return StatusCodes.Status200OK;

            default:
                logger.LogWarning(
                    "Webhook {Project} {Event} rejected: {Result}.",
                    project.Alias,
                    received.Kind,
                    received.Result);
                return StatusCodes.Status400BadRequest;
        }
    }

    /// <summary>Only fixed reasons and configured aliases can become keys, even for unknown routes.</summary>
    private void LogRefusal(string reason, string? project = null)
    {
        long suppressed;
        lock (_refusalLock)
        {
            long now = timeProvider.GetTimestamp();
            var key = (reason, project);
            if (_refusals.TryGetValue(key, out var previous)
                && timeProvider.GetElapsedTime(previous.LoggedAt, now) < RefusalLogInterval)
            {
                _refusals[key] = (previous.LoggedAt, previous.Suppressed + 1);
                return;
            }

            suppressed = previous.Suppressed;
            _refusals[key] = (now, 0);
        }

        logger.LogWarning(
            "Webhook request refused for {Project}. {Reason}. Suppressed {Suppressed} similar warnings since the last report.",
            project ?? "an unidentified project",
            reason,
            suppressed);
    }

    /// <summary>
    /// Picks the one project whose key may verify this delivery. The route key and the project ID are untrusted hints
    /// here: they never lead to trying a second project.
    /// </summary>
    private bool TrySelectProject(
        HttpContext context,
        ReadOnlySpan<byte> body,
        [NotNullWhen(true)] out ProjectContext? project)
    {
        project = null;
        if (context.Request.RouteValues.TryGetValue(RouteKeyParameter, out object? value))
        {
            return value is string routeKey && registry.TryGetByRoute(routeKey, out project);
        }

        return ProjectIdScanner.TryRead(body, out long projectId)
            && registry.TryGetByUnroutedId(projectId, out project);
    }

    private async Task<int> StoreAsync(ProjectContext project, string kind, NewInboxEntry entry)
    {
        InboxAcceptance acceptance;
        try
        {
            // Not linked to the request: an authentic event is worth keeping even when the sender stops waiting.
            using CancellationTokenSource timeout = new(StorageTimeout, timeProvider);
            acceptance = await inbox.AcceptAsync(entry, timeout.Token);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "Webhook {Project} {Event} could not be stored.", project.Alias, kind);
            return StatusCodes.Status503ServiceUnavailable;
        }

        if (acceptance == InboxAcceptance.Accepted)
        {
            inboxSignal.Notify();
        }

        logger.Log(
            entry.Kind == InboxKind.Command ? LogLevel.Information : LogLevel.Debug,
            "Webhook {Project} {Event} note {NoteId}: {Result} as {Kind}.",
            project.Alias,
            kind,
            entry.NoteId,
            acceptance,
            entry.Kind);
        return StatusCodes.Status200OK;
    }

    private static bool HasJsonContent(HttpRequest request)
    {
        if (!MediaTypeHeaderValue.TryParse(request.ContentType, out MediaTypeHeaderValue? contentType))
        {
            return false;
        }

        bool isUtf8 = !contentType.Charset.HasValue
            || HeaderUtilities.RemoveQuotes(contentType.Charset).Equals("utf-8", StringComparison.OrdinalIgnoreCase);
        return isUtf8 && contentType.MediaType.Equals("application/json", StringComparison.OrdinalIgnoreCase);
    }

    private static void Respond(HttpContext context, int statusCode)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = statusCode;
        if (statusCode == StatusCodes.Status503ServiceUnavailable)
        {
            context.Response.Headers.RetryAfter = RetryAfterSeconds;
        }
    }
}
