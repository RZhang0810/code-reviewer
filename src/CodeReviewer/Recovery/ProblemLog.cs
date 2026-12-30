using System.Collections.Concurrent;
using CodeReviewer.GitLab;
using CodeReviewer.Secrets;

namespace CodeReviewer.Recovery;

/// <summary>Logs a continuing problem once, and again only when its text changes or after it went away.</summary>
internal sealed class ProblemLog(ISecretRedactor redactor, ILogger<ProblemLog> logger)
{
    private readonly ConcurrentDictionary<(ProjectKey Project, string Subject), string> _open = new();

    public void Report(ProjectContext project, string subject, Exception exception) =>
        Report(project, subject, Describe(exception));

    public void Report(ProjectContext project, string subject, string problem)
    {
        (ProjectKey, string) key = (project.Key, subject);
        if (_open.TryGetValue(key, out string? known) && string.Equals(known, problem, StringComparison.Ordinal))
        {
            return;
        }

        _open[key] = problem;
        logger.LogWarning("{Project}: {Subject}: {Problem}", project.Alias, subject, problem);
    }

    public void Clear(ProjectContext project, string subject)
    {
        if (_open.TryRemove((project.Key, subject), out _))
        {
            logger.LogInformation("{Project}: {Subject}: working again.", project.Alias, subject);
        }
    }

    /// <summary>A short, sanitized description for the local log.</summary>
    public string Describe(Exception exception) => exception is GitLabException
        ? redactor.Summarize(exception.Message)
        : redactor.Summarize($"{exception.GetType().Name}: {exception.Message}");
}
