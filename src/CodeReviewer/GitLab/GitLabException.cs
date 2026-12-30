using System.Net;

namespace CodeReviewer.GitLab;

/// <summary>A classified GitLab API failure. The message is sanitized and safe to log.</summary>
public sealed class GitLabException(
    GitLabFailure failure,
    string message,
    HttpStatusCode? statusCode = null,
    TimeSpan? retryAfter = null,
    Exception? innerException = null) : Exception(message, innerException)
{
    public GitLabFailure Failure { get; } = failure;
    public HttpStatusCode? StatusCode { get; } = statusCode;
    public TimeSpan? RetryAfter { get; } = retryAfter;

    /// <summary>True when the same request can be tried again later.</summary>
    public bool IsTransient => Failure is GitLabFailure.RateLimited or GitLabFailure.Transient or GitLabFailure.Ambiguous;
}
