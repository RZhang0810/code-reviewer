using System.Net;
using System.Net.Http.Headers;
using System.Net.Mime;
using System.Text.Json;

namespace CodeReviewer.GitLab;

/// <summary>
/// Sends requests for one project with that project's token. Reads are retried with bounded backoff. Writes are sent
/// once, because repeating one could post a comment twice.
/// </summary>
internal sealed class GitLabConnection(
    ProjectContext project,
    string accessToken,
    RateLimitGate gate,
    IHttpClientFactory httpClientFactory,
    GitLabErrorMapper errors,
    LimitSettings limits,
    TimeProvider timeProvider,
    ILogger<GitLabConnection> logger)
{
    private const string TokenHeader = "PRIVATE-TOKEN";

    /// <summary>Longest wait inside one call. A longer pause is reported, so the caller can release its resources.</summary>
    private static readonly TimeSpan MaximumWait = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan FirstBackoff = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumBackoff = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Sends the request and passes a successful response to <paramref name="readAsync"/>. The deadline and the error
    /// handling cover reading the body too.
    /// </summary>
    public async Task<T> SendAsync<T>(
        GitLabRequest request,
        Func<HttpResponseMessage, CancellationToken, Task<T>> readAsync,
        CancellationToken cancellationToken)
    {
        int attempts = request.IsRead ? Math.Max(1, limits.MaxGitLabReadAttempts) : 1;
        for (int attempt = 1; ; attempt++)
        {
            await WaitForRateLimitAsync(request, cancellationToken);
            try
            {
                return await SendOnceAsync(request, readAsync, cancellationToken);
            }
            catch (GitLabException exception) when (attempt < attempts && CanRetry(exception))
            {
                TimeSpan delay = GetRetryDelay(exception, attempt);
                logger.LogWarning(
                    "A GitLab request for project {Project} failed. Attempt {Attempt} of {Attempts} starts in {DelaySeconds:F1} s. {Problem}",
                    project.Alias,
                    attempt + 1,
                    attempts,
                    delay.TotalSeconds,
                    exception.Message);
                await Task.Delay(delay, timeProvider, cancellationToken);
            }
        }
    }

    private async Task WaitForRateLimitAsync(GitLabRequest request, CancellationToken cancellationToken)
    {
        TimeSpan? remaining = await gate.WaitAsync(MaximumWait, cancellationToken);
        if (remaining is not null)
        {
            throw new GitLabException(
                GitLabFailure.RateLimited,
                $"{request.Operation} was not sent because GitLab is limiting requests for this project.",
                retryAfter: remaining);
        }
    }

    private async Task<T> SendOnceAsync<T>(
        GitLabRequest request,
        Func<HttpResponseMessage, CancellationToken, Task<T>> readAsync,
        CancellationToken cancellationToken)
    {
        TimeSpan timeout = TimeSpan.FromSeconds(Math.Max(1, limits.GitLabRequestTimeoutSeconds));
        using CancellationTokenSource deadline = new(timeout, timeProvider);
        using CancellationTokenSource linked =
            CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, deadline.Token);
        try
        {
            using HttpRequestMessage message = CreateMessage(request);
            HttpClient client = httpClientFactory.CreateClient(GitLabHttpClients.Api);
            using HttpResponseMessage response =
                await client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, linked.Token);
            if (!response.IsSuccessStatusCode && !(request.AllowsRedirect && IsRedirect(response.StatusCode)))
            {
                GitLabException failure = await errors.FromResponseAsync(request, response, linked.Token);
                PauseWhenLimited(failure);
                cancellationToken.ThrowIfCancellationRequested();
                throw failure;
            }

            return await readAsync(response, linked.Token);
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw errors.FromTimeout(request, exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException or InvalidDataException)
        {
            throw errors.FromNetworkError(request, exception);
        }
        catch (Exception exception) when (exception is JsonException or ResponseTooLargeException)
        {
            throw errors.FromUnreadableBody(request, exception);
        }
    }

    private HttpRequestMessage CreateMessage(GitLabRequest request)
    {
        Uri uri = request.ToUri(project.BaseUrl);
        if (!project.BaseUrl.IsBaseOf(uri))
        {
            throw new InvalidOperationException("A GitLab request must stay under the configured base URL.");
        }

        HttpRequestMessage message = new(request.Method, uri);
        message.Headers.TryAddWithoutValidation(TokenHeader, accessToken);
        if (request.Body is not null)
        {
            byte[] json = JsonSerializer.SerializeToUtf8Bytes(request.Body, request.Body.GetType(), GitLabJson.Options);
            message.Content = new ByteArrayContent(json);
            message.Content.Headers.ContentType = new MediaTypeHeaderValue(MediaTypeNames.Application.Json);
        }

        return message;
    }

    private void PauseWhenLimited(GitLabException failure)
    {
        if (failure is { Failure: GitLabFailure.RateLimited, RetryAfter: { } pause })
        {
            gate.Pause(pause);
        }
    }

    private static bool IsRedirect(HttpStatusCode status) => status is HttpStatusCode.MovedPermanently
        or HttpStatusCode.Found
        or HttpStatusCode.SeeOther
        or HttpStatusCode.TemporaryRedirect
        or HttpStatusCode.PermanentRedirect;

    private static bool CanRetry(GitLabException exception) =>
        exception.Failure is GitLabFailure.Transient or GitLabFailure.RateLimited
        && (exception.RetryAfter ?? TimeSpan.Zero) <= MaximumWait;

    /// <summary>Adds the random backoff to any time GitLab asked for, so parallel requests do not return together.</summary>
    private static TimeSpan GetRetryDelay(GitLabException exception, int attempt)
    {
        double exponential = FirstBackoff.TotalMilliseconds * Math.Pow(2, attempt - 1);
        double capped = Math.Min(exponential, MaximumBackoff.TotalMilliseconds);
        TimeSpan backoff = TimeSpan.FromMilliseconds(capped * (0.5 + (Random.Shared.NextDouble() / 2)));
        return backoff + (exception.RetryAfter ?? TimeSpan.Zero);
    }
}
