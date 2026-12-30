using System.Collections.Concurrent;
using CodeReviewer.Secrets;

namespace CodeReviewer.GitLab;

internal sealed class GitLabClientFactory(
    ISecretStore secrets,
    ISecretRedactor redactor,
    IHttpClientFactory httpClientFactory,
    GitLabErrorMapper errors,
    JobLogReader jobLogs,
    ReviewerSettings settings,
    TimeProvider timeProvider,
    ILogger<GitLabConnection> logger) : IGitLabClientFactory
{
    private readonly ConcurrentDictionary<ProjectKey, RateLimitGate> _gates = new();

    public IGitLabClient Create(ProjectContext project)
    {
        string accessToken = ReadAccessToken(project.Settings.AccessTokenRef);
        RateLimitGate gate = _gates.GetOrAdd(project.Key, _ => new RateLimitGate(timeProvider));
        GitLabConnection connection = new(
            project,
            accessToken,
            gate,
            httpClientFactory,
            errors,
            settings.Limits,
            timeProvider,
            logger);
        return new GitLabClient(project, connection, jobLogs);
    }

    private string ReadAccessToken(string reference)
    {
        string? token = secrets.TryRead(reference)?.Trim();
        if (string.IsNullOrEmpty(token))
        {
            throw new GitLabException(
                GitLabFailure.Unauthorized,
                $"Access token '{reference}' is not stored for this Windows account. Store it under that name.");
        }

        redactor.Register(token);

        // Checked here because an error from the HTTP header itself could repeat the value.
        if (token.Any(character => character is <= ' ' or > '~'))
        {
            throw new GitLabException(
                GitLabFailure.Unauthorized,
                $"Access token '{reference}' contains characters that a GitLab token cannot have. Store it again.");
        }

        return token;
    }
}
