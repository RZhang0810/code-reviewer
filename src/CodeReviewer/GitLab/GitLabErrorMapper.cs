using System.Net;
using System.Net.Http.Headers;
using System.Security.Authentication;
using System.Text.Json;
using CodeReviewer.Secrets;

namespace CodeReviewer.GitLab;

/// <summary>
/// Turns failed responses and network errors into classified exceptions. Messages hold the route template, the status
/// and a redacted GitLab message. They never hold the token, the query or a host name.
/// </summary>
internal sealed class GitLabErrorMapper(ISecretRedactor redactor, TimeProvider timeProvider)
{
    private const int MaximumErrorBytes = 64 * 1024;
    private const int MaximumDetailLength = 200;
    private const string AmbiguousWarning = " The write may have been applied.";

    private static readonly string[] DetailProperties = ["message", "error_description", "error"];

    // GitLab counts most limits per minute, so half of that is a fair guess when it sends no time.
    private static readonly TimeSpan DefaultRateLimitPause = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MinimumRetryAfter = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan MaximumRetryAfter = TimeSpan.FromHours(1);

    public async Task<GitLabException> FromResponseAsync(
        GitLabRequest request,
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        int status = (int)response.StatusCode;
        if (status is >= 300 and < 400)
        {
            return new GitLabException(
                GitLabFailure.Unexpected,
                $"{request.Operation} was redirected ({status}). Check the instance base URL, including its port and subpath.",
                response.StatusCode);
        }

        GitLabFailure failure = Classify(status, request.IsRead);
        string? detail = await ReadDetailAsync(response.Content, cancellationToken);
        string message = $"{request.Operation} returned {status}{(string.IsNullOrEmpty(detail) ? "." : $": {detail}")}";
        return new GitLabException(
            failure,
            AddWarning(message, failure),
            response.StatusCode,
            ReadRetryAfter(response.Headers, failure));
    }

    public GitLabException FromTimeout(GitLabRequest request, Exception exception)
    {
        GitLabFailure failure = request.IsRead ? GitLabFailure.Transient : GitLabFailure.Ambiguous;
        return new GitLabException(
            failure,
            AddWarning($"{request.Operation} timed out.", failure),
            innerException: exception);
    }

    public GitLabException FromNetworkError(GitLabRequest request, Exception exception)
    {
        if (exception.InnerException is AuthenticationException)
        {
            return new GitLabException(
                GitLabFailure.Unexpected,
                $"{request.Operation} failed because the TLS certificate of the GitLab instance could not be verified.",
                innerException: exception);
        }

        HttpRequestError? error = (exception as HttpRequestException)?.HttpRequestError
            ?? (exception as HttpIOException)?.HttpRequestError;
        bool wasNeverSent = error is HttpRequestError.NameResolutionError
            or HttpRequestError.ConnectionError
            or HttpRequestError.SecureConnectionError
            or HttpRequestError.ProxyTunnelError;
        GitLabFailure failure = request.IsRead || wasNeverSent ? GitLabFailure.Transient : GitLabFailure.Ambiguous;
        string reason = error is null or HttpRequestError.Unknown ? exception.GetType().Name : error.Value.ToString();
        return new GitLabException(
            failure,
            AddWarning($"{request.Operation} failed with a network error ({reason}).", failure),
            innerException: exception);
    }

    /// <summary>Handles a successful status whose body could not be used.</summary>
    public GitLabException FromUnreadableBody(GitLabRequest request, Exception exception)
    {
        GitLabFailure failure = request.IsRead ? GitLabFailure.Unexpected : GitLabFailure.Ambiguous;
        string reason = exception is ResponseTooLargeException
            ? "a response over the size limit"
            : "something other than the expected JSON. Check the instance base URL";
        return new GitLabException(
            failure,
            AddWarning($"{request.Operation} returned {reason}.", failure),
            innerException: exception);
    }

    private static GitLabFailure Classify(int status, bool isRead) => status switch
    {
        400 or 422 => GitLabFailure.Invalid,
        401 => GitLabFailure.Unauthorized,
        403 => GitLabFailure.Forbidden,
        404 => GitLabFailure.NotFound,
        409 => GitLabFailure.Conflict,
        429 => GitLabFailure.RateLimited,
        408 or >= 500 => isRead ? GitLabFailure.Transient : GitLabFailure.Ambiguous,
        _ => GitLabFailure.Unexpected
    };

    private static string AddWarning(string message, GitLabFailure failure) =>
        failure == GitLabFailure.Ambiguous ? message + AmbiguousWarning : message;

    private TimeSpan? ReadRetryAfter(HttpResponseHeaders headers, GitLabFailure failure)
    {
        if (failure is not (GitLabFailure.RateLimited or GitLabFailure.Transient or GitLabFailure.Ambiguous))
        {
            return null;
        }

        TimeSpan? requested = headers.RetryAfter?.Delta
            ?? (headers.RetryAfter?.Date - timeProvider.GetUtcNow())
            ?? ReadLimitReset(headers);
        if (requested is null)
        {
            return failure == GitLabFailure.RateLimited ? DefaultRateLimitPause : null;
        }

        return TimeSpan.FromTicks(Math.Clamp(requested.Value.Ticks, MinimumRetryAfter.Ticks, MaximumRetryAfter.Ticks));
    }

    private TimeSpan? ReadLimitReset(HttpResponseHeaders headers)
    {
        if (!headers.TryGetValues("RateLimit-Reset", out IEnumerable<string>? values)
            || !long.TryParse(values.FirstOrDefault(), out long resetAt))
        {
            return null;
        }

        long seconds = Math.Clamp(
            resetAt,
            0,
            DateTimeOffset.MaxValue.ToUnixTimeSeconds()) - timeProvider.GetUtcNow().ToUnixTimeSeconds();
        return TimeSpan.FromSeconds(seconds);
    }

    /// <summary>Reads GitLab's own explanation. A body that cannot be read must not hide the status, so it is skipped.</summary>
    private async Task<string?> ReadDetailAsync(HttpContent content, CancellationToken cancellationToken)
    {
        try
        {
            ReadOnlyMemory<byte> body = await BoundedContent.ReadAsync(content, MaximumErrorBytes, cancellationToken);
            using JsonDocument document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                ? redactor.Summarize(FindDetail(document.RootElement), MaximumDetailLength)
                : null;
        }
        catch (Exception exception) when (exception is JsonException
            or IOException
            or InvalidDataException
            or HttpRequestException
            or OperationCanceledException
            or ResponseTooLargeException)
        {
            return null;
        }
    }

    private static string? FindDetail(JsonElement root)
    {
        foreach (string name in DetailProperties)
        {
            if (root.TryGetProperty(name, out JsonElement value) && value.ValueKind != JsonValueKind.Null)
            {
                return value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText();
            }
        }

        return null;
    }
}
